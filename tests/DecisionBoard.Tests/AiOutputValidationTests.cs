using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using DecisionBoard.Api.Domain;
using DecisionBoard.Api.Infrastructure;
using Microsoft.EntityFrameworkCore;
using System.Collections.Concurrent;
using static DecisionBoard.Tests.TestSupport;

namespace DecisionBoard.Tests;

public class AiOutputValidationTests
{
    [Fact]
    public void SupersededDecision_IsDroppedFromConflicts()
    {
        var entries = new[]
        {
            new KnowledgeEntry { Id = 1, Title = "舊決定", Body = "銀行轉帳", SupersededById = 2 },
            new KnowledgeEntry { Id = 2, Title = "現行決定", Body = "信用卡付款" }
        };
        var proposal = new Proposal("摘要", new("標題", "內文"), [],
            [new(1, "銀行轉帳", "舊衝突"), new(2, "信用卡付款", "現行衝突")], []);
        var conflict = Assert.Single(ProposalValidator.Validate(proposal, entries, true).Conflicts);
        Assert.Equal(2, conflict.KnowledgeId);
        Assert.True(AnswerValidator.Validate(new(true, "先前版本", [new(1, "銀行轉帳")]), entries).Answered);
    }

    [Fact]
    public async Task SentSystem_ContainsAllFieldLengthLimits()
    {
        var handler = new PromptCaptureHandler();
        using var http = new HttpClient(handler);
        var provider = new AnthropicAiProvider("sk-ant-test", "test-model", http, new());
        await Assert.ThrowsAsync<DomainException>(() => provider.AnswerAsync(new("問題", []), default));
        var system = JsonNode.Parse(handler.Body)!["system"]!.ToString();
        foreach (var rule in new[]
        {
            "summary（摘要）1000", "title（標題）200", "decision.body（決定內文）4000",
            "explanation（說明）1000", "questions（待釐清問題）每題 500", "answer（回答）2000"
        }) Assert.Contains(rule, system);
    }

    private sealed class PromptCaptureHandler : HttpMessageHandler
    {
        public string Body { get; private set; } = "";

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            Body = await request.Content!.ReadAsStringAsync(cancellationToken);
            return new(HttpStatusCode.BadRequest) { Content = new StringContent("{}") };
        }
    }

    [Theory]
    [InlineData("foreign")]
    [InlineData("fakeQuote")]
    [InlineData("noTasks")]
    [InlineData("tooLong")]
    [InlineData("failure")]
    [InlineData("timeout")]
    public async Task UntrustedProposal_FilterOrFail(string mode)
    {
        var ai = new ControlledAi();
        ai.Propose = async (input, token) =>
        {
            if (mode == "failure") throw new InvalidOperationException("private_details");
            if (mode == "timeout") throw new OperationCanceledException();
            var p = await new DemoAiProvider().ProposeAsync(input, token);
            return mode switch
            {
                "foreign" => p with { Conflicts = [new(9999, input.Knowledge[0].Body, "說明")] },
                "fakeQuote" => p with { Conflicts = [new(2, "捏造的內容", "說明")] },
                "tooLong" => p with { Summary = new string('字', 1001) },
                _ => p
            };
        };
        using var app = new TestApp { Provider = ai };
        using var client = await app.Login();
        if (mode == "noTasks")
        {
            using var scope = app.Services.CreateScope();
            await scope.ServiceProvider.GetRequiredService<BoardDb>().Agents.Where(a => a.ProjectId == 1).ExecuteUpdateAsync(s => s.SetProperty(a => a.AllowCreateTasks, false));
        }
        var item = await Move(client, await Create(client, "付款銀行轉帳", "付款僅支援銀行轉帳，暫不接信用卡。"), Stage(await Board(client), "Story", 1));
        var detail = await Json(await client.GetAsync($"/api/projects/1/work-items/{Id(item)}"));
        var failed = mode is "tooLong" or "failure" or "timeout";
        var run = await Wait(client, Id(detail["runs"]![0]!), failed ? "Failed" : "AwaitingApproval");
        if (failed)
        {
            Assert.Equal(mode == "tooLong" ? "ai_invalid_output" : mode == "timeout" ? "ai_timeout" : "ai_failed", run["errorCode"]!.ToString());
            Assert.Null(run["proposal"]);
            Assert.DoesNotContain("private_details", run.ToJsonString());
        }
        else if (mode == "noTasks")
        {
            Assert.Empty(run["proposal"]!["tasks"]!.AsArray());
            await Json(await client.PostAsJsonAsync($"/api/projects/1/runs/{Id(run)}/approve", Approval(item, run)));
            Assert.Empty((await Json(await client.GetAsync($"/api/projects/1/work-items/{Id(item)}")))["children"]!.AsArray());
        }
        else Assert.Empty(run["proposal"]!["conflicts"]!.AsArray());
    }

    [Theory]
    [InlineData("foreign")]
    [InlineData("fakeQuote")]
    [InlineData("tooLong")]
    public async Task UntrustedAnswer_NoInventedSources(string mode)
    {
        var ai = new ControlledAi { Answer = (input, _) => Task.FromResult(new Answer(true, mode == "tooLong" ? new string('字', 2001) : "有答案", [new(mode == "foreign" ? 99999 : 2, mode == "foreign" ? input.Knowledge[0].Body : "捏造的原文")])) };
        using var app = new TestApp { Provider = ai };
        using var client = await app.Login();
        var response = await client.PostAsJsonAsync("/api/projects/1/ask", new { question = "付款銀行轉帳" });
        if (mode == "tooLong") await Error(response, 502, "ai_invalid_output");
        else
        {
            var answer = await Json(response);
            Assert.False(answer["answered"]!.GetValue<bool>());
            Assert.Equal("查不到", answer["answer"]!.ToString());
            Assert.Empty(answer["citations"]!.AsArray());
        }
    }

    [Fact]
    public async Task OnlyQuestionParticles_DoesNotCallAi()
    {
        var ai = new ControlledAi();
        using var app = new TestApp { Provider = ai };
        using var client = await app.Login();
        using (var scope = app.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<BoardDb>();
            var entry = new KnowledgeEntry { ProjectId = 1, Title = "請問是否可以嗎", Body = "請問是否可以嗎", DecidedById = 1 };
            db.KnowledgeEntries.Add(entry);
            await db.SaveChangesAsync();
            await new Retrieval(db).IndexAsync(entry);
        }
        var answer = await Json(await client.PostAsJsonAsync("/api/projects/1/ask", new { question = "請問是否可以嗎" }));
        Assert.False(answer["answered"]!.GetValue<bool>());
        Assert.Equal(0, ai.Answers);
    }

    [Theory]
    [InlineData("summary")]
    [InlineData("title")]
    [InlineData("body")]
    [InlineData("tasks")]
    [InlineData("conflicts")]
    [InlineData("questions")]
    [InlineData("taskTitle")]
    [InlineData("taskDescription")]
    [InlineData("question")]
    public void ProposalLimit_RejectsOversizedField(string field)
    {
        var p = new Proposal("摘要", new("標題", "內文"), [], [], []);
        p = field switch
        {
            "summary" => p with { Summary = new string('字', 1001) },
            "title" => p with { Decision = new(new string('字', 201), "內文") },
            "body" => p with { Decision = new("標題", new string('字', 4001)) },
            "tasks" => p with { Tasks = Enumerable.Repeat(new TaskDraft("工作", ""), 11).ToList() },
            "conflicts" => p with { Conflicts = Enumerable.Repeat(new Conflict(1, "原文", "說明"), 11).ToList() },
            "questions" => p with { Questions = Enumerable.Repeat("問題", 11).ToList() },
            "taskTitle" => p with { Tasks = [new(new string('字', 201), "")] },
            "taskDescription" => p with { Tasks = [new("工作", new string('字', 8001))] },
            _ => p with { Questions = [new string('字', 501)] }
        };
        Assert.Equal("ai_invalid_output", Assert.Throws<DomainException>(() => ProposalValidator.Validate(p, [], true)).Code);
    }

    [Fact]
    public void ValidQuote_IgnoresWhitespaceAndOnlyAcceptsSuppliedIds()
    {
        var entries = new[] { new KnowledgeEntry { Id = 1, Title = "標題", Body = "銀行 轉帳" } };
        var p = new Proposal("摘要", new("標題", "內文"), [], [new(1, "銀行\n轉帳", "說明"), new(2, "銀行轉帳", "說明"), new(1, "其他內容", "說明")], []);
        Assert.Single(ProposalValidator.Validate(p, entries, true).Conflicts);
        Assert.True(AnswerValidator.Validate(new(true, "答案", [new(1, "銀行轉帳")]), entries).Answered);
        Assert.Equal("ai_invalid_output", Assert.Throws<DomainException>(() => AnswerValidator.Validate(new(true, "答案", Enumerable.Repeat(new Citation(1, "標題"), 21).ToList()), entries)).Code);
    }

    [Fact]
    public async Task DemoProposal_LargestAllowedCardFitsLimits()
    {
        var lines = Enumerable.Range(1, 40).Select(number => $"- 項目 {number} " + new string('字', 240));
        var item = new WorkItem { Title = new string('題', 200), Description = string.Join('\n', lines)[..8000] };
        var proposal = await new DemoAiProvider().ProposeAsync(new(item, new Agent(), []), CancellationToken.None);
        var valid = ProposalValidator.Validate(proposal, [], true);
        Assert.Equal(10, valid.Tasks.Count);
        Assert.Contains("示範模式", valid.Decision.Body);
    }
}

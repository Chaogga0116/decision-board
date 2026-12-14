using System.Net.Http.Json;
using System.Text.Json.Nodes;
using DecisionBoard.Api.Domain;
using DecisionBoard.Api.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using static DecisionBoard.Tests.TestSupport;
using static DecisionBoard.Tests.ManagementApiTests;

namespace DecisionBoard.Tests;

public class DefectRegressionTests
{
    [Fact]
    public async Task D1_ResolvedQuestionWithDifferentWordsCanBeAskedAgain()
    {
        using var app = new TestApp();
        using var client = await app.Login();
        const string question = "冷藏包裹可以寄到離島嗎";
        var first = await Json(await client.PostAsJsonAsync(Root + "ask", new { question }));
        Assert.False(first["answered"]!.GetValue<bool>());
        var gap = Assert.Single((await Json(await client.GetAsync(Root + "knowledge/gaps"))).AsArray())!;
        var entry = await Json(await client.PostAsJsonAsync(Root + "knowledge", new
        {
            title = "配送範圍", body = "只送本島，外島客人請改用自取。", resolvesQuestionId = Id(gap)
        }));
        Assert.Empty((await Json(await client.GetAsync(Root + "knowledge/gaps"))).AsArray());
        var again = await Json(await client.PostAsJsonAsync(Root + "ask", new { question }));
        Assert.True(again["answered"]!.GetValue<bool>());
        Assert.Equal(Id(entry), Id(again["citations"]![0]!, "knowledgeId"));
        Assert.Equal("只送本島，外島客人請改用自取", again["citations"]![0]!["quote"]!.ToString());
        var saved = (await Json(await client.GetAsync(Root + "knowledge"))).AsArray()
            .Single(knowledge => Id(knowledge!) == Id(entry))!;
        Assert.Equal(question, saved["relatedQuestion"]!.ToString());
        var ordinary = await Json(await client.PostAsJsonAsync(Root + "knowledge", new
        {
            title = "一般決定", body = "沒有指定問題。"
        }));
        Assert.Null(ordinary["relatedQuestion"]);
    }

    [Fact]
    public async Task D2_ApprovedThenEditedCanRetryAndAdvanceAfterNewApproval()
    {
        using var app = new TestApp();
        using var client = await app.Login();
        var (item, run) = await Propose(client);
        item = await Json(await client.PostAsJsonAsync(Root + $"runs/{Id(run)}/approve", Approval(item, run)));
        item = await Json(await client.PatchAsJsonAsync(Root + $"work-items/{Id(item)}", new
        {
            version = Id(item, "version"), title = "新的報表規則", description = "報表改成每週寄送。"
        }));
        var next = Stage(await Board(client), "Story", 2);
        await Error(await client.PostAsJsonAsync(Root + $"work-items/{Id(item)}/move", new
        {
            version = Id(item, "version"), toStageId = next, note = DefaultNote
        }), 409, "approval_required");
        var retry = await Json(await client.PostAsJsonAsync(Root + $"work-items/{Id(item)}/runs", new { }));
        retry = await Wait(client, Id(retry));
        Assert.Equal(Id(item, "contentVersion"), Id(retry, "contentVersion"));
        item = await Json(await client.PostAsJsonAsync(Root + $"runs/{Id(retry)}/approve", Approval(item, retry)));
        // 同意後可以帶著說明送進檢查階段；檢查結果由示範檢查員決定，這裡只守「能前進」。
        var moved = await Move(client, item, next, DefaultNote);
        Assert.Equal(next, Id(moved, "stageId"));
        await Settled(client, Id((await Detail(client, moved))["runs"]![0]!));
    }

    [Fact]
    public async Task D3_ExistingCardCanRetryAfterInitialStageGetsAgent()
    {
        using var app = new TestApp();
        using var client = await app.Login();
        var item = await Create(client);
        var flow = await Workflow(client);
        var start = flow["stages"]!.AsArray().Single(stage => Id(stage!) == Id(item, "stageId"))!;
        start["agentId"] = 1;
        start["requiresApproval"] = true;
        await Json(await client.PutAsJsonAsync(Root + "workflow", flow));
        var next = Stage(await Board(client), "Story", 1);
        await Error(await client.PostAsJsonAsync(Root + $"work-items/{Id(item)}/move", new
        {
            version = Id(item, "version"), toStageId = next
        }), 409, "approval_required");
        var retry = await Json(await client.PostAsJsonAsync(Root + $"work-items/{Id(item)}/runs", new { }));
        retry = await Wait(client, Id(retry));
        Assert.Equal(Id(item, "stageId"), Id(retry, "stageId"));
        item = await Json(await client.PostAsJsonAsync(Root + $"runs/{Id(retry)}/approve", Approval(item, retry)));
        Assert.Equal(next, Id(await Move(client, item, next), "stageId"));
    }

    [Theory]
    [InlineData(RunStatus.Queued)]
    [InlineData(RunStatus.Running)]
    [InlineData(RunStatus.AwaitingApproval)]
    public async Task D4_RebindingCannotDeleteAgentWithUnfinishedRun(RunStatus status)
    {
        using var app = new TestApp();
        using var client = await app.Login();
        var (item, run) = await Propose(client);
        var replacement = await Json(await client.PostAsJsonAsync(Root + "agents", new
        {
            name = "替代分析師", instructions = "整理需求", skillIds = Array.Empty<int>()
        }));
        var flow = await Workflow(client);
        foreach (var stage in flow["stages"]!.AsArray().Where(stage => stage!["agentId"]?.GetValue<int>() == 1))
            stage!["agentId"] = Id(replacement);
        await Json(await client.PutAsJsonAsync(Root + "workflow", flow));
        using var scope = app.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<BoardDb>();
        await db.AiRuns.Where(saved => saved.Id == Id(run))
            .ExecuteUpdateAsync(update => update.SetProperty(saved => saved.Status, status));
        var response = await client.DeleteAsync(Root + "agents/1");
        await Error(response, 409, "agent_in_use");
        Assert.Contains("工作還沒結束", JsonNode.Parse(await response.Content.ReadAsStringAsync())!["title"]!.ToString());
        await db.AiRuns.Where(saved => saved.Id == Id(run))
            .ExecuteUpdateAsync(update => update.SetProperty(saved => saved.Status, RunStatus.AwaitingApproval));
        await Json(await client.PostAsJsonAsync(Root + $"runs/{Id(run)}/approve", Approval(item, run)));
        await Json(await client.DeleteAsync(Root + "agents/1"));
    }

    [Theory]
    [InlineData(RunStatus.Queued)]
    [InlineData(RunStatus.Running)]
    [InlineData(RunStatus.AwaitingApproval)]
    [InlineData(RunStatus.Approved)]
    public async Task BR11_AnyBlockingRunForCurrentStageAndContentPreventsRetry(RunStatus status)
    {
        using var app = new TestApp();
        using var client = await app.Login();
        var (item, run) = await Propose(client);
        using var scope = app.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<BoardDb>();
        await db.AiRuns.Where(saved => saved.Id == Id(run))
            .ExecuteUpdateAsync(update => update.SetProperty(saved => saved.Status, status));
        db.AiRuns.Add(new()
        {
            ProjectId = 1, WorkItemId = Id(item), StageId = Id(item, "stageId"), AgentId = 1,
            ContentVersion = Id(item, "contentVersion"), Status = RunStatus.Failed
        });
        await db.SaveChangesAsync();
        await Error(await client.PostAsJsonAsync(Root + $"work-items/{Id(item)}/runs", new { }),
            409, "run_not_retryable");
        Assert.Equal(2, await db.AiRuns.CountAsync(saved => saved.WorkItemId == Id(item)));
    }

    [Fact]
    public void D1_RelatedQuestionCannotBeUsedAsQuote()
    {
        var entry = new KnowledgeEntry
        {
            Id = 1, Title = "配送範圍", Body = "只送本島。", RelatedQuestion = "冷藏包裹可以寄到離島嗎"
        };
        Assert.False(ProposalValidator.QuoteValid(1, entry.RelatedQuestion, [entry]));
        Assert.False(AnswerValidator.Validate(new(true, "答案", [new(1, entry.RelatedQuestion)]), [entry]).Answered);
        Assert.True(AnswerValidator.Validate(new(true, "答案", [new(1, entry.Body)]), [entry]).Answered);
    }

    [Theory]
    [InlineData("stages")]
    [InlineData("transitions")]
    public async Task D5_NullWorkflowEntryReturnsReasonsAndLeavesDataUnchanged(string list)
    {
        using var app = new TestApp();
        using var client = await app.Login();
        var before = await Workflow(client);
        var invalid = before.DeepClone();
        invalid[list]!.AsArray().Add(null);
        var response = await client.PutAsJsonAsync(Root + "workflow", invalid);
        await Error(response, 422, "workflow_invalid");
        var reasons = JsonNode.Parse(await response.Content.ReadAsStringAsync())!["reasons"]!.AsArray();
        Assert.Contains(reasons, reason => reason!.ToString().Contains("空白項目", StringComparison.Ordinal));
        Assert.Equal(before.ToJsonString(), (await Workflow(client)).ToJsonString());
    }

    [Theory]
    [InlineData("Story", "重複", "順序不可重複")]
    [InlineData("Task", "重複", "順序不可重複")]
    [InlineData("Story", "起點", "起點必須排最前")]
    [InlineData("Task", "起點", "起點必須排最前")]
    [InlineData("Story", "終點", "終點必須排在所有非終點之後")]
    [InlineData("Task", "終點", "終點必須排在所有非終點之後")]
    public async Task D6_InvalidOrderReturnsReasonsAndLeavesDataUnchanged(string kind, string rule, string expected)
    {
        using var app = new TestApp();
        using var client = await app.Login();
        var before = await Workflow(client);
        var invalid = before.DeepClone();
        var stages = invalid["stages"]!.AsArray().Where(stage => stage!["kind"]!.ToString() == kind).ToArray();
        if (rule == "重複") stages[1]!["order"] = Id(stages[2]!, "order");
        if (rule == "起點") stages[0]!["order"] = -1 + stages.Length * 2;
        if (rule == "終點") stages[^1]!["order"] = -1;
        var response = await client.PutAsJsonAsync(Root + "workflow", invalid);
        await Error(response, 422, "workflow_invalid");
        var reasons = JsonNode.Parse(await response.Content.ReadAsStringAsync())!["reasons"]!.AsArray();
        Assert.Contains(reasons, reason => reason!.ToString().Contains(expected, StringComparison.Ordinal));
        Assert.Equal(before.ToJsonString(), (await Workflow(client)).ToJsonString());
    }
}

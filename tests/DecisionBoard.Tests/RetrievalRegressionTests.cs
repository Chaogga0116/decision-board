using DecisionBoard.Api.Domain;
using DecisionBoard.Api.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using static DecisionBoard.Tests.TestSupport;

namespace DecisionBoard.Tests;

public class RetrievalRegressionTests
{
    [Fact]
    public async Task F1_ApiTwoReplacementsStillRejectsUnrelatedQuestions()
    {
        using var app = new TestApp();
        using var client = await app.Login();
        var questions = new[] { "報表字體大小是多少", "報表要給誰看" };
        foreach (var question in questions)
            Assert.False((await Json(await client.PostAsJsonAsync("/api/projects/1/ask", new { question })))
                ["answered"]!.GetValue<bool>());
        var currentId = 0;
        foreach (var title in new[] { "報表每天自動寄送", "報表改成每週寄送" })
        {
            var (item, run) = await Propose(client, title, title + "，不做手動匯出。");
            await Json(await client.PostAsJsonAsync($"/api/projects/1/runs/{Id(run)}/approve", new
            {
                version = Id(item, "version"), resolutions = run["proposal"]!["conflicts"]!.AsArray()
                    .Select(c => new { knowledgeId = Id(c!, "knowledgeId"), action = "supersede" })
            }));
            var knowledge = await Json(await client.GetAsync("/api/projects/1/knowledge"));
            currentId = Id(knowledge.AsArray().Single(k => k!["title"]!.ToString() == title)!);
        }
        foreach (var question in questions)
            Assert.False((await Json(await client.PostAsJsonAsync("/api/projects/1/ask", new { question })))
                ["answered"]!.GetValue<bool>());
        foreach (var question in new[] { "報表手動匯出", "報表寄送的規則是什麼" })
        {
            var answer = await Json(await client.PostAsJsonAsync("/api/projects/1/ask", new { question }));
            Assert.True(answer["answered"]!.GetValue<bool>());
            Assert.Equal(currentId, Id(answer["citations"]![0]!, "knowledgeId"));
        }
    }
    [Theory]
    [InlineData("報表字體大小是多少")]
    [InlineData("報表要給誰看")]
    [InlineData("報表手動匯出", true)]
    [InlineData("報表寄送的規則是什麼", true)]
    public async Task F1_RelevanceMustHoldBeforeAndAfterReplacements(string question, bool relevant = false)
    {
        var entries = new List<KnowledgeEntry>
        {
            new() { Id = 1, ProjectId = 1, Title = "報表只做手動匯出",
                Body = "報表只做手動匯出，不做每日自動寄送。理由：格式還沒定案，先避免寄錯。" }
        };
        var ai = new DemoAiProvider();
        var before = await ai.AnswerAsync(new(question, entries), default);
        if (!relevant) Assert.False(before.Answered);
        entries[0].SupersededById = 2;
        entries.Add(new() { Id = 2, ProjectId = 1, Title = "報表每天寄送", Body = "報表每天寄送。",
            SupersededById = 3 });
        entries.Add(new() { Id = 3, ProjectId = 1, Title = "報表每週寄送", Body = "報表改成每週寄送。" });
        var after = await ai.AnswerAsync(new(question, entries), default);
        Assert.Equal(relevant, after.Answered);
        if (relevant) Assert.Equal(3, after.Citations[0].KnowledgeId);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task F2_LongChainKeepsRankedHitBeforeCompleteHistory(bool oldestHit)
    {
        using var app = new TestApp();
        using var client = await app.Login();
        using var scope = app.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<BoardDb>();
        await db.Database.ExecuteSqlRawAsync("DELETE FROM knowledge_fts");
        var chain = Enumerable.Range(0, 26).Select(i => new KnowledgeEntry
        {
            ProjectId = 1, DecidedById = 1, Title = i == 0 ? "報表手動匯出" : "報表現行規則",
            Body = "報表內容。", DecidedAt = DateTime.UnixEpoch.AddDays(i)
        }).ToArray();
        var other = new KnowledgeEntry { ProjectId = 1, DecidedById = 1, Title = "無關的新決定",
            Body = "無關內容。", DecidedAt = DateTime.UtcNow };
        db.KnowledgeEntries.AddRange(chain.Append(other));
        await db.SaveChangesAsync();
        for (var i = 0; i < chain.Length - 1; i++) chain[i].SupersededById = chain[i + 1].Id;
        await db.SaveChangesAsync();
        var best = chain[oldestHit ? 0 : 20];
        var retrieval = new Retrieval(db);
        await retrieval.IndexAsync(best);
        await retrieval.IndexAsync(other);
        var result = await retrieval.SearchAsync(1, TextGrams.Split(best.Title + " 無關"));
        Assert.Equal(27, result.Count);
        Assert.Equal(best.Id, result[0].Id);
        Assert.Equal(other.Id, result[1].Id);
        Assert.Contains(result, entry => entry.Id == other.Id);
        Assert.Equal(chain.Append(other).Select(e => e.Id).Order(),
            result.Select(e => e.Id).Order());
        var answer = AnswerValidator.Validate(
            await new DemoAiProvider().AnswerAsync(new("報表手動匯出", result), default), result);
        Assert.True(answer.Answered);
        Assert.Equal(chain[^1].Id, answer.Citations[0].KnowledgeId);
        Assert.Equal(26, answer.Citations.Count);
        Assert.False((await new DemoAiProvider().AnswerAsync(new("報表字體大小是多少", result), default)).Answered);
    }
}

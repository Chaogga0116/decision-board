using System.Data.Common;
using Microsoft.EntityFrameworkCore.Diagnostics;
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

public class RetrievalTests : IClassFixture<TestApp>
{
    private readonly TestApp app;

    public RetrievalTests(TestApp app) => this.app = app;

    private async Task WithDb(Func<BoardDb, Task> action)
    {
        using var scope = app.Services.CreateScope();
        await action(scope.ServiceProvider.GetRequiredService<BoardDb>());
    }

    [Fact]
    public async Task SeedStory_ApproveSupersede_AnswerContainsHistory()
    {
        using var client = await app.Login();
        var board = await Board(client);
        var item = board["workItems"]!.AsArray().Single(i => i!["title"]!.GetValue<string>() == "報表改成每天自動寄送")!;
        item = await Move(client, item, Stage(board, "Story", 1));
        var detail = await Json(await client.GetAsync($"/api/projects/1/work-items/{Id(item)}"));
        var run = await Wait(client, Id(detail["runs"]![0]!));
        Assert.Equal(2, run["proposal"]!["tasks"]!.AsArray().Count);
        Assert.Contains(run["proposal"]!["conflicts"]!.AsArray(), c => Id(c!, "knowledgeId") == 1);
        await Json(await client.PostAsJsonAsync($"/api/projects/1/runs/{Id(run)}/approve", new
        {
            version = Id(item, "version"),
            resolutions = run["proposal"]!["conflicts"]!.AsArray().Select(c => new { knowledgeId = Id(c!, "knowledgeId"), action = "supersede" })
        }));
        detail = await Json(await client.GetAsync($"/api/projects/1/work-items/{Id(item)}"));
        Assert.Equal(2, detail["children"]!.AsArray().Count);
        var knowledge = await Json(await client.GetAsync("/api/projects/1/knowledge"));
        Assert.NotNull(knowledge.AsArray().Single(k => Id(k!) == 1)!["supersededById"]);
        var answer = await Json(await client.PostAsJsonAsync("/api/projects/1/ask", new { question = "報表可以自動寄送嗎" }));
        Assert.True(answer["answered"]!.GetValue<bool>());
        Assert.StartsWith("目前的決定是「報表改成每天自動寄送」：", answer["answer"]!.GetValue<string>());
        Assert.Contains("先前的決定（由舊到新）：", answer["answer"]!.GetValue<string>());
        Assert.Equal(2, answer["citations"]!.AsArray().Count);
        Assert.Equal("demo", answer["provider"]!.GetValue<string>());
    }

    [Fact]
    public async Task Retrieval_IsolatedAndInjectionSafe()
    {
        using var client = await app.Login();
        var before = (await Json(await client.GetAsync("/api/projects/1/knowledge"))).ToJsonString();
        var answer = await Json(await client.PostAsJsonAsync("/api/projects/1/ask", new { question = "請假要提前幾天" }));
        Assert.False(answer["answered"]!.GetValue<bool>());
        Assert.DoesNotContain("特休", answer.ToJsonString());
        foreach (var question in new[] { "匯出", "付款", "\" OR * '; DROP TABLE KnowledgeEntries;", "請問是否可以嗎" })
            await Json(await client.PostAsJsonAsync("/api/projects/1/ask", new { question }));
        Assert.Equal(before, (await Json(await client.GetAsync("/api/projects/1/knowledge"))).ToJsonString());
    }

    [Fact]
    public async Task Retrieval_TwoCharacterTermsFindEntries()
    {
        using var client = await app.Login();
        await WithDb(async db =>
        {
            var retrieval = new Retrieval(db);
            Assert.Contains(await retrieval.SearchAsync(1, TextGrams.Question("匯出")), k => k.Id == 1);
            Assert.Contains(await retrieval.SearchAsync(1, TextGrams.Question("付款")), k => k.Id == 2);
            Assert.Empty(await retrieval.SearchAsync(2, TextGrams.Question("付款")));
        });
    }

    [Fact]
    public async Task Retrieval_ProjectFilterBeforeTopSix()
    {
        using var client = await app.Login();
        await WithDb(async db =>
        {
            var retrieval = new Retrieval(db);
            var entries = new List<KnowledgeEntry>();
            try
            {
                for (var i = 0; i < 6; i++)
                {
                    var entry = new KnowledgeEntry { ProjectId = 2, Title = "付款", Body = "付款", DecidedById = 4 };
                    entries.Add(entry);
                    db.KnowledgeEntries.Add(entry);
                    await db.SaveChangesAsync();
                    await retrieval.IndexAsync(entry);
                }
                Assert.Contains(await retrieval.SearchAsync(1, TextGrams.Split("付款")), k => k.Id == 2);
            }
            finally
            {
                foreach (var entry in entries) await db.Database.ExecuteSqlInterpolatedAsync($"DELETE FROM knowledge_fts WHERE rowid = {entry.Id}");
                db.KnowledgeEntries.RemoveRange(entries);
                await db.SaveChangesAsync();
            }
        });
    }

    [Theory]
    [InlineData(4, false)]
    [InlineData(26, false)]
    [InlineData(26, true)]
    public async Task A1_ThreeReplacementsAndLongChainKeepCompleteHistory(int count, bool changedVocabulary)
    {
        using var app = new TestApp();
        using var client = await app.Login();
        using var scope = app.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<BoardDb>();
        var entries = Enumerable.Range(0, count).Select(index => new KnowledgeEntry
        {
            ProjectId = 1,
            DecidedById = 1,
            Title = $"鏈條版本{index}",
            Body = "內文。理由。",
            DecidedAt = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc).AddDays(index)
        }).ToArray();
        if (changedVocabulary)
        {
            foreach (var entry in entries.Skip(1)) entry.Title = "全新現況";
        }
        db.KnowledgeEntries.AddRange(entries);
        await db.SaveChangesAsync();
        for (var index = 0; index < count - 1; index++) entries[index].SupersededById = entries[index + 1].Id;
        await db.SaveChangesAsync();
        await db.Database.ExecuteSqlRawAsync("DELETE FROM knowledge_fts");
        var retrieval = new Retrieval(db);
        await retrieval.IndexAsync(entries[0]);
        var knowledge = await retrieval.SearchAsync(1, TextGrams.Split("鏈條版本"));
        Assert.Equal(count, knowledge.Count);
        Assert.Equal(entries.Select(entry => entry.Id).Order(), knowledge.Select(entry => entry.Id).Order());
        Assert.Equal(entries[0].Id, knowledge[0].Id);
        var answer = AnswerValidator.Validate(await new DemoAiProvider().AnswerAsync(new("鏈條版本", knowledge), default), knowledge);
        Assert.StartsWith($"目前的決定是「{entries[^1].Title}」", answer.AnswerText);
        Assert.Equal(knowledge.Count, answer.Citations.Count);
        Assert.Equal(entries[^1].Id, answer.Citations[0].KnowledgeId);
    }

    [Fact]
    public async Task A1_FullHistoryIsNotRejectedBySingleAnswerLengthLimit()
    {
        var entries = Enumerable.Range(0, 3).Select(index => new KnowledgeEntry
        {
            Id = index + 1,
            ProjectId = 1,
            Title = $"報表版本{index}",
            Body = new string('字', 1000) + "。理由。",
            SupersededById = index < 2 ? index + 2 : null,
            DecidedAt = DateTime.UnixEpoch.AddDays(index)
        }).ToList();
        var answer = await new DemoAiProvider().AnswerAsync(new("報表版本", entries), default);
        Assert.True(answer.AnswerText.Length > 2000);
        var validated = AnswerValidator.Validate(answer, entries);
        Assert.Equal(answer.AnswerText, validated.AnswerText);
        Assert.Equal(3, validated.Citations.Count);
        Assert.Throws<DomainException>(() => AnswerValidator.Validate(answer with { AnswerText = new string('字', 4000) }, entries));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    public async Task A1_EveryHitReturnsEntireChainAndCurrentDecision(int hit)
    {
        using var app = new TestApp();
        using var client = await app.Login();
        using var scope = app.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<BoardDb>();
        var retrieval = new Retrieval(db);
        await db.Database.ExecuteSqlRawAsync("DELETE FROM knowledge_fts");
        var entries = Enumerable.Range(0, 3).Select(index => new KnowledgeEntry
        {
            ProjectId = 1,
            DecidedById = 1,
            Title = new[] { "手動匯出", "每天寄送", "每週寄送" }[index],
            Body = $"版本{index}。補充說明。",
            DecidedAt = new DateTime(2026, 12, 1 + index, 20, 0, 0, DateTimeKind.Utc)
        }).ToArray();
        db.KnowledgeEntries.AddRange(entries);
        await db.SaveChangesAsync();
        for (var index = 0; index < 2; index++) entries[index].SupersededById = entries[index + 1].Id;
        await db.SaveChangesAsync();
        await retrieval.IndexAsync(entries[hit]);
        var knowledge = await retrieval.SearchAsync(1, TextGrams.Split(entries[hit].Title));
        Assert.Equal(entries.Select(entry => entry.Id).Order(), knowledge.Select(entry => entry.Id).Order());
        var answer = await new DemoAiProvider().AnswerAsync(new(entries[hit].Title, knowledge), default);
        Assert.StartsWith("目前的決定是「每週寄送」：版本2。補充說明。\n先前的決定（由舊到新）：", answer.AnswerText);
        Assert.Contains("- 2026-12-02「手動匯出」：版本0", answer.AnswerText);
        Assert.Contains("- 2026-12-03「每天寄送」：版本1", answer.AnswerText);
        Assert.Equal(entries[2].Id, answer.Citations[0].KnowledgeId);
        Assert.Equal(3, answer.Citations.Count);
    }

    [Fact]
    public async Task A1_CycleTerminatesAndNeverCrossesProject()
    {
        using var app = new TestApp();
        using var client = await app.Login();
        using var scope = app.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<BoardDb>();
        var entries = Enumerable.Range(0, 4).Select(index => new KnowledgeEntry
        {
            ProjectId = index == 3 ? 2 : 1,
            Title = $"循環{index}",
            Body = "循環決定",
            DecidedById = 1
        }).ToArray();
        db.KnowledgeEntries.AddRange(entries);
        await db.SaveChangesAsync();
        for (var index = 0; index < 3; index++) entries[index].SupersededById = entries[(index + 1) % 3].Id;
        entries[3].SupersededById = entries[0].Id;
        await db.SaveChangesAsync();
        var retrieval = new Retrieval(db);
        await retrieval.IndexAsync(entries[0]);
        var knowledge = await retrieval.SearchAsync(1, TextGrams.Split("循環0")).WaitAsync(TimeSpan.FromSeconds(3));
        Assert.Equal(3, knowledge.Count);
        Assert.All(knowledge, entry => Assert.Equal(1, entry.ProjectId));
        var answer = await new DemoAiProvider().AnswerAsync(new("循環決定", knowledge), default);
        Assert.False(answer.Answered);
    }
}

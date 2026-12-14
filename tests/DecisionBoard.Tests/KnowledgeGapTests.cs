using System.Net.Http.Json;
using System.Text.Json.Nodes;
using DecisionBoard.Api.Domain;
using DecisionBoard.Api.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using static DecisionBoard.Tests.TestSupport;

namespace DecisionBoard.Tests;

public class KnowledgeGapTests
{
    private const string Root = "/api/projects/1/";

    [Fact]
    public async Task Gap_ResolveFailureRollsBackDecisionIndexAndAllRecords()
    {
        using var app = new TestApp();
        using var client = await app.Login();
        await Json(await client.PostAsJsonAsync(Root + "ask", new { question = "發票怎麼寄送" }));
        var before = await Json(await client.GetAsync(Root + "knowledge/gaps"));
        using var scope = app.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<BoardDb>();
        await db.Database.ExecuteSqlRawAsync("""
            CREATE TRIGGER reject_resolve BEFORE UPDATE ON QaRecords
            BEGIN SELECT RAISE(ABORT, 'test_failure'); END
            """);
        await Error(await client.PostAsJsonAsync(Root + "knowledge", new
        {
            title = "發票寄送規則", body = "發票以電子郵件寄送。", resolvesQuestionId = Id(before[0]!)
        }), 500, "internal_error");
        Assert.Equal(before.ToJsonString(), (await Json(await client.GetAsync(Root + "knowledge/gaps"))).ToJsonString());
        Assert.Equal(4, await db.KnowledgeEntries.CountAsync(k => k.ProjectId == 1));
        Assert.Empty(await new Retrieval(db).SearchAsync(1, TextGrams.Split("發票")));
    }

    [Fact]
    public async Task Gap_LongDecisionCanStillBeAnswered()
    {
        using var app = new TestApp();
        using var client = await app.Login();
        const string question = "客服電話是多少";
        await Json(await client.PostAsJsonAsync(Root + "ask", new { question }));
        var gap = (await Json(await client.GetAsync(Root + "knowledge/gaps")))[0]!;
        var body = "客服電話是 02-0000-0000。" + new string('註', 3900);
        await Json(await client.PostAsJsonAsync(Root + "knowledge",
            new { title = "客服電話", body, resolvesQuestionId = Id(gap) }));
        var answer = await Json(await client.PostAsJsonAsync(Root + "ask", new { question }));
        Assert.True(answer["answered"]!.GetValue<bool>());
        Assert.Contains("02-0000-0000", answer["answer"]!.ToString());
    }

    [Fact]
    public async Task Gap_AskGroupResolveAndAskAgain()
    {
        using var app = new TestApp();
        using var client = await app.Login();
        foreach (var question in new[] { "發票怎麼寄送", "  發票怎麼寄送  " })
        {
            var answer = await Json(await client.PostAsJsonAsync(Root + "ask", new { question }));
            Assert.False(answer["answered"]!.GetValue<bool>());
        }
        var gaps = await Json(await client.GetAsync(Root + "knowledge/gaps"));
        var gap = Assert.Single(gaps.AsArray())!;
        Assert.Equal("發票怎麼寄送", gap["question"]!.ToString());
        Assert.Equal(2, Id(gap, "count"));
        Assert.NotNull(gap["lastAskedAt"]);
        var entry = await Json(await client.PostAsJsonAsync(Root + "knowledge", new
        {
            title = "發票寄送規則", body = "發票以電子郵件寄送。", resolvesQuestionId = Id(gap)
        }));
        Assert.Empty((await Json(await client.GetAsync(Root + "knowledge/gaps"))).AsArray());
        var again = await Json(await client.PostAsJsonAsync(Root + "ask", new { question = "發票怎麼寄送" }));
        Assert.True(again["answered"]!.GetValue<bool>());
        Assert.Equal(Id(entry), Id(again["citations"]![0]!, "knowledgeId"));
        using var scope = app.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<BoardDb>();
        var records = await db.QaRecords.Where(q => !q.Answered).ToListAsync();
        Assert.Equal(2, records.Count);
        foreach (var record in records)
            Assert.Equal(Id(entry), (int?)record.GetType().GetProperty("ResolvedByKnowledgeId")!.GetValue(record));
    }

    [Fact]
    public async Task Gaps_LatestFiftyOnlyUnansweredAndUnresolved()
    {
        using var app = new TestApp();
        using var client = await app.Login();
        using var scope = app.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<BoardDb>();
        db.QaRecords.AddRange(Enumerable.Range(0, 55).Select(i => new QaRecord
        {
            ProjectId = 1, UserId = 1, Question = "缺口" + i, CreatedAt = DateTime.UnixEpoch.AddMinutes(i)
        }));
        db.QaRecords.Add(new() { ProjectId = 1, UserId = 1, Question = "已回答", Answered = true });
        db.QaRecords.Add(new() { ProjectId = 2, UserId = 4, Question = "別的專案" });
        await db.SaveChangesAsync();
        var gaps = await Json(await client.GetAsync(Root + "knowledge/gaps"));
        Assert.Equal(50, gaps.AsArray().Count);
        Assert.Equal("缺口54", gaps[0]!["question"]!.ToString());
        Assert.Equal("缺口5", gaps[49]!["question"]!.ToString());
    }

    [Fact]
    public async Task DraftSeed_ApproveSupersedeCompleteTasksAndAnswerCurrentWithHistory()
    {
        using var app = new TestApp();
        using var client = await app.Login();
        var board = await Board(client);
        var item = board["workItems"]!.AsArray().Single(i => i!["title"]!.ToString() == "新增訂單前要先有草稿")!;
        Assert.Equal("客戶希望新增訂單時可以先存成草稿，確認後再正式儲存。\n- 新增「存成草稿」按鈕\n" +
            "- 草稿清單可以繼續編輯\n- 正式送出後移除草稿", item["description"]!.ToString());
        var old = (await Json(await client.GetAsync(Root + "knowledge"))).AsArray().Single(k => Id(k!) == 4)!;
        Assert.Equal("新增訂單只需要儲存，不做草稿。理由：第一版先讓流程跑起來。", old["body"]!.ToString());
        Assert.StartsWith("2026-12-10", old["decidedAt"]!.ToString());
        item = await Move(client, item, Stage(board, "Story", 1));
        var detail = await Json(await client.GetAsync(Root + $"work-items/{Id(item)}"));
        var run = await Wait(client, Id(detail["runs"]![0]!));
        Assert.Contains(run["proposal"]!["conflicts"]!.AsArray(), c => Id(c!, "knowledgeId") == 4);
        item = await Json(await client.PostAsJsonAsync(Root + $"runs/{Id(run)}/approve", new
        {
            version = Id(item, "version"), resolutions = run["proposal"]!["conflicts"]!.AsArray()
                .Select(c => new { knowledgeId = Id(c!, "knowledgeId"), action = "supersede" })
        }));
        detail = await Json(await client.GetAsync(Root + $"work-items/{Id(item)}"));
        Assert.Equal(3, detail["children"]!.AsArray().Count);
        foreach (var child in detail["children"]!.AsArray())
        {
            var task = await Move(client, child!, Stage(board, "Task", 1));
            var (reviewed, _) = await SubmitForReview(client, task, Stage(board, "Task", 2));
            Assert.Equal(Stage(board, "Task", 3), Id(reviewed, "stageId"));
            await Move(client, reviewed, Stage(board, "Task", 4));
        }
        // 檢查通過後故事自動到第 3 階段，最後一步由人放進終點。
        item = (await SubmitForReview(client, item, Stage(board, "Story", 2))).Item;
        Assert.Equal(Stage(board, "Story", 3), Id(item, "stageId"));
        await Move(client, item, Stage(board, "Story", 4));
        var answer = await Json(await client.PostAsJsonAsync(Root + "ask", new { question = "新增訂單有草稿嗎" }));
        Assert.True(answer["answered"]!.GetValue<bool>());
        Assert.StartsWith("目前的決定是「新增訂單前要先有草稿」", answer["answer"]!.ToString());
        Assert.Contains("先前的決定", answer["answer"]!.ToString());
        Assert.Contains("新增訂單只需要儲存", answer["answer"]!.ToString());
        Assert.True(answer["citations"]![0]!["isCurrent"]!.GetValue<bool>());
        Assert.Equal(4, Id(answer["citations"]![1]!, "knowledgeId"));
    }
}

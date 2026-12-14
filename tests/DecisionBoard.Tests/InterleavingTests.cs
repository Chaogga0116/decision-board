using System.Data.Common;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using DecisionBoard.Api.Domain;
using DecisionBoard.Api.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using static DecisionBoard.Tests.ManagementApiTests;
using static DecisionBoard.Tests.TestSupport;

namespace DecisionBoard.Tests;

// 兩件事剛好交錯：讀到一半時核對完成、核對到一半時決定被取代。
public class InterleavingTests
{
    private const string Root = "/api/projects/1/";

    // 在指定的查詢送出前插入一段動作，重現「讀完卡片、還沒讀 AI 工作」的那一刻。
    private class BeforeQuery(string table) : DbCommandInterceptor
    {
        private Func<Task>? pending;

        public void Arm(Func<Task> action) => pending = action;

        public override async ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
            DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result,
            CancellationToken cancellationToken = default)
        {
            if (command.CommandText.Contains(table) && Interlocked.Exchange(ref pending, null) is { } action) await action();
            return result;
        }
    }

    // 在一次儲存提交之後、回應送出之前插入一段動作。
    private class AfterCommit : DbTransactionInterceptor
    {
        private Func<Task>? pending;

        public void Arm(Func<Task> action) => pending = action;

        public override async Task TransactionCommittedAsync(DbTransaction transaction,
            TransactionEndEventData eventData, CancellationToken cancellationToken = default)
        {
            if (Interlocked.Exchange(ref pending, null) is { } action) await action();
        }
    }

    private static (ControlledAi Ai, TaskCompletionSource Started, TaskCompletionSource Gate) GatedReviewer(
        Func<ReviewInput, Review> answer)
    {
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var ai = new ControlledAi
        {
            Review = async (input, token) =>
            {
                started.TrySetResult();
                await gate.Task.WaitAsync(token);
                return answer(input);
            }
        };
        return (ai, started, gate);
    }

    // 看板與卡片明細各由好幾個查詢拼成，必須是同一個時間點；混到新舊資料時，畫面會以為沒有工作在跑而停止更新。
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Read_WhileReviewCompletes_ReturnsOneMomentNotAMixture(bool detail)
    {
        var (ai, started, gate) = GatedReviewer(_ => new(true, "符合目前的決定", []));
        var pause = new BeforeQuery("\"AiRuns\"");
        using var app = new TestApp
        {
            Provider = ai,
            ConfigureServices = services =>
                services.ConfigureDbContext<BoardDb>(options => options.AddInterceptors(pause))
        };
        using var client = await app.Login();
        var board = await Board(client);
        var moved = await Move(client, Card(board, 6), Stage(board, "Task", 2), DefaultNote);
        await started.Task.WaitAsync(TimeSpan.FromSeconds(10));
        var runId = Id((await Detail(client, moved))["runs"]![0]!);
        pause.Arm(async () =>
        {
            gate.SetResult();
            Assert.Equal("Approved", (await Settled(client, runId))["status"]!.ToString());
        });
        var (stageId, status) = detail ? FromDetail(await Detail(client, moved)) : FromBoard(await Board(client));
        Assert.Equal(Stage(board, "Task", 2), stageId);
        Assert.Equal("Running", status);
        (stageId, status) = FromBoard(await Board(client));
        Assert.Equal(Stage(board, "Task", 3), stageId);
        Assert.Null(status);

        static (int, string?) FromDetail(JsonNode item) =>
            (Id(item, "stageId"), item["runs"]![0]!["status"]!.ToString());
        (int, string?) FromBoard(JsonNode data) => (Id(Card(data, 6), "stageId"), data["latestRuns"]!.AsArray()
            .SingleOrDefault(run => Id(run!, "workItemId") == Id(moved))?["status"]!.ToString());
    }

    // BR-15：甲存檔剛提交、回應還沒送出時乙又存了一次；甲拿到的必須是自己那一版，再存才會被擋下。
    [Fact]
    public async Task Workflow_SavedAgainBeforeResponse_FirstResponseKeepsItsOwnVersion()
    {
        var pause = new AfterCommit();
        using var app = new TestApp
        {
            ConfigureServices = services =>
                services.ConfigureDbContext<BoardDb>(options => options.AddInterceptors(pause))
        };
        using var client = await app.Login();
        async Task<JsonNode> Rename(JsonNode flow, string name)
        {
            flow["stages"]!.AsArray().First(stage => Id(stage!, "order") == 1)!["name"] = name;
            return await Json(await client.PutAsJsonAsync(Root + "workflow", flow));
        }
        var original = await Workflow(client);
        pause.Arm(async () => await Rename(await Workflow(client), "乙版"));
        var first = await Rename(original.DeepClone(), "甲版");
        Assert.Equal(Id(original, "version") + 1, Id(first, "version"));
        Assert.Contains(first["stages"]!.AsArray(), stage => stage!["name"]!.ToString() == "甲版");
        await Error(await client.PutAsJsonAsync(Root + "workflow", first), 409, "version_conflict");
        Assert.Contains((await Workflow(client))["stages"]!.AsArray(), stage => stage!["name"]!.ToString() == "乙版");
    }

    // BR-05：核對依據的決定在途中被取代，相符或不符都已經不算數，卡片不動；重新核對看的是新的決定。
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Review_DecisionSupersededWhileRunning_LateResultIsStaleAndCardStays(bool passes)
    {
        KnowledgeEntry? Target(IEnumerable<KnowledgeEntry> entries) =>
            entries.FirstOrDefault(entry => entry.SupersededById is null && entry.Body.Contains("銀行轉帳"));
        var seen = new List<int>();
        var (ai, started, gate) = GatedReviewer(input =>
        {
            seen.AddRange(input.Knowledge.Where(entry => entry.SupersededById is null).Select(entry => entry.Id));
            return passes || Target(input.Knowledge) is not { } found
                ? new(true, "符合目前的決定", [])
                : new(false, "不符", [new(found.Id, found.Body, "付款方式不同")]);
        });
        ai.Propose = (input, _) => Task.FromResult(new Proposal("摘要", new("付款允許信用卡", "付款可以用信用卡。"), [],
            [new(Target(input.Knowledge)!.Id, Target(input.Knowledge)!.Body, "付款方式改變")], []));
        using var app = new TestApp { Provider = ai };
        using var client = await app.Login();
        var board = await Board(client);
        var (story, proposal) = await Propose(client, "付款改成可以用信用卡", "付款目前只支援銀行轉帳，要加信用卡。");
        var old = Id(proposal["proposal"]!["conflicts"]![0]!, "knowledgeId");
        var moved = await Move(client, Card(board, 8), Stage(board, "Task", 2), "付款頁加上信用卡，原本只有銀行轉帳");
        await started.Task.WaitAsync(TimeSpan.FromSeconds(10));
        await Json(await client.PostAsJsonAsync($"{Root}runs/{Id(proposal)}/approve",
            new { version = Id(story, "version"), resolutions = new[] { new { knowledgeId = old, action = "supersede" } } }));
        gate.SetResult();
        var run = await Settled(client, Id((await Detail(client, moved))["runs"]![0]!));
        Assert.Contains(old, seen);
        Assert.Equal("Stale", run["status"]!.ToString());
        Assert.Null(run["review"]);
        var after = await Detail(client, moved);
        Assert.Equal(Id(moved, "stageId"), Id(after, "stageId"));
        Assert.Equal(Id(moved, "version"), Id(after, "version"));
        seen.Clear();
        var retry = await Json(await client.PostAsJsonAsync($"{Root}work-items/{Id(moved)}/runs", new { }));
        Assert.Equal("Approved", (await Settled(client, Id(retry)))["status"]!.ToString());
        Assert.DoesNotContain(old, seen);
    }
}

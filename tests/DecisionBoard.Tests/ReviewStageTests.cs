using System.Net.Http.Json;
using System.Text.Json.Nodes;
using DecisionBoard.Api.Domain;
using DecisionBoard.Api.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using static DecisionBoard.Tests.TestSupport;

namespace DecisionBoard.Tests;

// 檢查階段：帶說明送進去、檢查員核對決定、通過往前或不符退回，全部自動完成。
public class ReviewStageTests
{
    private static string MoveUrl(JsonNode item) => $"/api/projects/1/work-items/{Id(item)}/move";

    private static async Task<JsonNode> DecisionNamed(HttpClient client, string title) =>
        (await Json(await client.GetAsync("/api/projects/1/knowledge"))).AsArray()
            .Single(entry => entry!["title"]!.ToString() == title)!;

    private static JsonArray Reviews(JsonNode board) => board["reviews"]!.AsArray();

    private static Review Pass => new(true, "符合目前的決定", []);

    // BR-22：通過就自動到下一個階段，run 記為 Approved，沒有人決定、並記下移到哪裡。
    [Fact]
    public async Task Review_Passed_MovesCardToNextStageAndRecordsApprovedRun()
    {
        using var app = new TestApp { Provider = PassingReviewer() };
        using var client = await app.Login();
        var board = await Board(client);
        var (item, run) = await SubmitForReview(client, Card(board, 6), Stage(board, "Task", 2));
        Assert.Equal("Approved", run["status"]!.ToString());
        Assert.Null(run["decidedById"]);
        Assert.Equal(Stage(board, "Task", 3), Id(run, "movedToStageId"));
        Assert.Equal(Stage(board, "Task", 3), Id(item, "stageId"));
        Assert.True(run["review"]!["passed"]!.GetValue<bool>());
        Assert.Equal(DefaultNote, run["note"]!.ToString());
    }

    // BR-22：不符就退回上一個階段，run 記為 Rejected，Findings 附上決定編號與決定原文。
    [Fact]
    public async Task Review_Rejected_ReturnsCardToPreviousStageWithDecisionAndQuote()
    {
        using var app = new TestApp();
        using var client = await app.Login();
        var board = await Board(client);
        var (item, run) = await SubmitForReview(client, Card(board, 8), Stage(board, "Task", 2), "已在付款頁加上信用卡選項");
        Assert.Equal("Rejected", run["status"]!.ToString());
        Assert.Null(run["decidedById"]);
        Assert.Equal(Stage(board, "Task", 1), Id(run, "movedToStageId"));
        Assert.Equal(Stage(board, "Task", 1), Id(item, "stageId"));
        Assert.False(run["review"]!["passed"]!.GetValue<bool>());
        var decision = await DecisionNamed(client, "付款只支援銀行轉帳");
        var finding = Assert.Single(run["review"]!["findings"]!.AsArray(),
            candidate => Id(candidate!, "knowledgeId") == Id(decision))!;
        Assert.Contains(finding["quote"]!.ToString(), decision["body"]!.ToString());
    }

    // BR-22：下一個階段是終點時不自動進，卡片留在檢查階段，由人放進終點。
    [Fact]
    public async Task Review_Passed_WhenNextStageIsTerminal_KeepsCardAndPersonCanFinish()
    {
        using var app = new TestApp { Provider = PassingReviewer() };
        using var client = await app.Login();
        using (var scope = app.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<BoardDb>();
            var stages = await db.Stages.Where(stage => stage.ProjectId == 1 && stage.Kind == ItemKind.Task).ToListAsync();
            var review = stages.Single(stage => stage.Order == 2);
            var e2e = stages.Single(stage => stage.Order == 3);
            var done = stages.Single(stage => stage.Order == 4);
            db.StageTransitions.RemoveRange(await db.StageTransitions
                .Where(path => path.FromStageId == review.Id && path.ToStageId == e2e.Id).ToListAsync());
            db.StageTransitions.Add(new() { FromStageId = review.Id, ToStageId = done.Id });
            await db.SaveChangesAsync();
        }
        var board = await Board(client);
        var (item, run) = await SubmitForReview(client, Card(board, 6), Stage(board, "Task", 2));
        Assert.Equal("Approved", run["status"]!.ToString());
        Assert.Null(run["movedToStageId"]);
        Assert.Equal(Stage(board, "Task", 2), Id(item, "stageId"));
        Assert.Empty(Reviews(await Board(client)));
        var finished = await Move(client, item, Stage(board, "Task", 4));
        Assert.Equal(Stage(board, "Task", 4), Id(finished, "stageId"));
    }

    // BR-22：只認最近一次檢查；先通過、退回重做後，新的檢查還沒有通過就不能往後。
    [Theory]
    [InlineData("pending")]
    [InlineData("failed")]
    public async Task Review_AfterReworkWithoutNewPass_EarlierPassDoesNotClearForwardMove(string latest)
    {
        var calls = 0;
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var ai = new ControlledAi
        {
            Review = async (_, token) =>
            {
                if (Interlocked.Increment(ref calls) == 1) return Pass;
                if (latest == "failed") throw new InvalidOperationException("替身故障");
                await gate.Task.WaitAsync(token);
                return Pass;
            }
        };
        using var app = new TestApp { Provider = ai };
        using var client = await app.Login();
        var board = await Board(client);
        var (passed, first) = await SubmitForReview(client, Card(board, 6), Stage(board, "Task", 2));
        Assert.Equal("Approved", first["status"]!.ToString());
        Assert.Equal(Stage(board, "Task", 3), Id(passed, "stageId"));
        var reworked = await Move(client, passed, Stage(board, "Task", 2), "重做後再送一次");
        var secondId = (await Detail(client, reworked))["runs"]![0]!;
        if (latest == "failed") Assert.Equal("Failed", (await Settled(client, Id(secondId)))["status"]!.ToString());
        var before = await Detail(client, reworked);
        await Error(await client.PostAsJsonAsync(MoveUrl(before), MoveBody(before, Stage(board, "Task", 3))),
            409, "approval_required");
        var after = await Detail(client, reworked);
        Assert.Equal(Id(before, "stageId"), Id(after, "stageId"));
        Assert.Equal(Id(before, "version"), Id(after, "version"));
        if (latest == "pending")
        {
            gate.SetResult();
            await Settled(client, Id(secondId));
            Assert.Equal(Stage(board, "Task", 3), Id(await Detail(client, reworked), "stageId"));
        }
    }

    // BR-23：說不符卻沒給出存在於決定裡的原文，run 失敗，卡片留在檢查階段。
    [Theory]
    [InlineData("emptyFindings")]
    [InlineData("fakeQuote")]
    [InlineData("unknownDecision")]
    public async Task Review_FailedWithoutValidQuote_FailsRunAndKeepsCardInReviewStage(string mode)
    {
        var ai = new ControlledAi
        {
            Review = (_, _) => Task.FromResult(new Review(false, "不符", mode switch
            {
                "fakeQuote" => [new(2, "決定裡根本沒有這句話", "說明")],
                "unknownDecision" => [new(9999, "付款僅支援銀行轉帳", "說明")],
                _ => []
            }))
        };
        using var app = new TestApp { Provider = ai };
        using var client = await app.Login();
        var board = await Board(client);
        var reviewStage = Stage(board, "Task", 2);
        var moved = await Move(client, Card(board, 6), reviewStage, DefaultNote);
        var run = await Settled(client, Id((await Detail(client, moved))["runs"]![0]!));
        Assert.Equal("Failed", run["status"]!.ToString());
        Assert.Equal("ai_invalid_output", run["errorCode"]!.ToString());
        Assert.Null(run["review"]);
        Assert.Null(run["movedToStageId"]);
        var after = await Detail(client, moved);
        Assert.Equal(reviewStage, Id(after, "stageId"));
        Assert.Equal(Id(moved, "version"), Id(after, "version"));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public async Task MoveToReviewStage_WithoutNote_Returns400AndCardUnchanged(string? note)
    {
        using var app = new TestApp { Provider = PassingReviewer() };
        using var client = await app.Login();
        var board = await Board(client);
        var card = Card(board, 6);
        await Error(await client.PostAsJsonAsync(MoveUrl(card), MoveBody(card, Stage(board, "Task", 2), note)),
            400, "validation_failed");
        var after = await Detail(client, card);
        Assert.Equal(Id(card, "stageId"), Id(after, "stageId"));
        Assert.Equal(Id(card, "version"), Id(after, "version"));
        Assert.Empty(after["runs"]!.AsArray());
    }

    [Fact]
    public async Task MoveToReviewStage_NoteOver2000Characters_Returns400AndCardUnchanged()
    {
        using var app = new TestApp { Provider = PassingReviewer() };
        using var client = await app.Login();
        var board = await Board(client);
        var card = Card(board, 6);
        await Error(await client.PostAsJsonAsync(MoveUrl(card),
            MoveBody(card, Stage(board, "Task", 2), new string('字', 2001))), 400, "validation_failed");
        var after = await Detail(client, card);
        Assert.Equal(Id(card, "stageId"), Id(after, "stageId"));
        Assert.Equal(Id(card, "version"), Id(after, "version"));
        Assert.Empty(after["runs"]!.AsArray());
    }

    [Fact]
    public async Task MoveToReviewStage_NoteOfExactly2000Characters_IsAccepted()
    {
        using var app = new TestApp { Provider = PassingReviewer() };
        using var client = await app.Login();
        var board = await Board(client);
        var (item, run) = await SubmitForReview(client, Card(board, 6), Stage(board, "Task", 2), new string('字', 2000));
        Assert.Equal(2000, run["note"]!.ToString().Length);
        Assert.Equal("Approved", run["status"]!.ToString());
        Assert.Equal(Stage(board, "Task", 3), Id(item, "stageId"));
    }

    // BR-17：說明裡有像金鑰的字串，沿用祕密掃描，不送給 AI，卡片留在檢查階段。
    [Fact]
    public async Task MoveToReviewStage_NoteWithSecret_FailsBeforeProviderAndKeepsCard()
    {
        var calls = 0;
        var ai = new ControlledAi
        {
            Review = (_, _) =>
            {
                Interlocked.Increment(ref calls);
                return Task.FromResult(Pass);
            }
        };
        using var app = new TestApp { Provider = ai };
        using var client = await app.Login();
        var board = await Board(client);
        var (item, run) = await SubmitForReview(client, Card(board, 6), Stage(board, "Task", 2), "金鑰是 sk-12345678901234567890");
        Assert.Equal("Failed", run["status"]!.ToString());
        Assert.Equal("secret_detected", run["errorCode"]!.ToString());
        Assert.Equal(0, calls);
        Assert.Equal(Stage(board, "Task", 2), Id(item, "stageId"));
    }

    // 檢查逾時或失敗時卡片不動；重試沿用同一份說明，之後通過才往前。
    [Theory]
    [InlineData("timeout", "ai_timeout")]
    [InlineData("failure", "ai_failed")]
    public async Task Review_TimeoutOrFailure_KeepsCardAndRetryReusesSameNote(string mode, string code)
    {
        var calls = 0;
        var ai = new ControlledAi
        {
            Review = (_, _) => Interlocked.Increment(ref calls) == 1
                ? Task.FromException<Review>(mode == "timeout" ? new OperationCanceledException() : new InvalidOperationException("替身故障"))
                : Task.FromResult(Pass)
        };
        using var app = new TestApp { Provider = ai };
        using var client = await app.Login();
        var board = await Board(client);
        const string note = "第一次送檢時寫的說明";
        var (item, failed) = await SubmitForReview(client, Card(board, 6), Stage(board, "Task", 2), note);
        Assert.Equal("Failed", failed["status"]!.ToString());
        Assert.Equal(code, failed["errorCode"]!.ToString());
        Assert.Equal(Stage(board, "Task", 2), Id(item, "stageId"));
        var retry = await Settled(client, Id(await Json(await client.PostAsJsonAsync(
            $"/api/projects/1/work-items/{Id(item)}/runs", new { }))));
        Assert.NotEqual(Id(failed), Id(retry));
        Assert.Equal(note, retry["note"]!.ToString());
        Assert.Equal("Approved", retry["status"]!.ToString());
        Assert.Equal("Failed", (await Json(await client.GetAsync($"/api/projects/1/runs/{Id(failed)}")))["status"]!.ToString());
        Assert.Equal(Stage(board, "Task", 3), Id(await Detail(client, item), "stageId"));
    }

    // 看板的 Reviews 只在卡片仍在檢查結果送去的階段時才有。
    [Fact]
    public async Task Board_Reviews_AppearOnlyWhileCardStaysInStageTheResultSentItTo()
    {
        using var app = new TestApp { Provider = PassingReviewer() };
        using var client = await app.Login();
        var board = await Board(client);
        Assert.Empty(Reviews(board));
        var (item, run) = await SubmitForReview(client, Card(board, 6), Stage(board, "Task", 2));
        var entry = Assert.Single(Reviews(await Board(client)))!;
        Assert.Equal(Id(item), Id(entry, "workItemId"));
        Assert.Equal(Id(run), Id(entry, "runId"));
        Assert.True(entry["passed"]!.GetValue<bool>());
        Assert.Equal(0, Id(entry, "findings"));
        await Move(client, item, Stage(board, "Task", 4));
        Assert.Empty(Reviews(await Board(client)));
    }

    [Fact]
    public async Task Board_Reviews_RejectedResultShowsFindingCountUntilCardMovesAway()
    {
        using var app = new TestApp();
        using var client = await app.Login();
        var board = await Board(client);
        var (item, run) = await SubmitForReview(client, Card(board, 8), Stage(board, "Task", 2), "已在付款頁加上信用卡選項");
        var entry = Assert.Single(Reviews(await Board(client)))!;
        Assert.Equal(Id(item), Id(entry, "workItemId"));
        Assert.False(entry["passed"]!.GetValue<bool>());
        Assert.Equal(run["review"]!["findings"]!.AsArray().Count, Id(entry, "findings"));
        await Move(client, item, Stage(board, "Task", 0));
        Assert.Empty(Reviews(await Board(client)));
    }

    [Fact]
    public async Task Viewer_SeesBoardWithReviewsButCannotMove()
    {
        using var app = new TestApp { Provider = PassingReviewer() };
        using var owner = await app.Login();
        using var viewer = await app.Login("mei");
        var board = await Board(owner);
        var (item, _) = await SubmitForReview(owner, Card(board, 6), Stage(board, "Task", 2));
        var seen = Assert.Single(Reviews(await Board(viewer)))!;
        Assert.Equal(Id(item), Id(seen, "workItemId"));
        await Error(await viewer.PostAsJsonAsync(MoveUrl(item), MoveBody(item, Stage(board, "Task", 4))), 403, "forbidden");
        var after = await Detail(owner, item);
        Assert.Equal(Id(item, "stageId"), Id(after, "stageId"));
        Assert.Equal(Id(item, "version"), Id(after, "version"));
    }
}

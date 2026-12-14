using System.Net.Http.Json;
using System.Text.Json.Nodes;
using DecisionBoard.Api.Domain;
using DecisionBoard.Api.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using static DecisionBoard.Tests.TestSupport;

namespace DecisionBoard.Tests;

// 故事完成規則、指派、整張直接做（不拆 task）。
public class CardRulesTests
{
    private static string MoveUrl(JsonNode item) => $"/api/projects/1/work-items/{Id(item)}/move";

    private static async Task SetTasksDone(TestApp app, params int[] numbers)
    {
        using var scope = app.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<BoardDb>();
        var done = await db.Stages.SingleAsync(stage => stage.ProjectId == 1 && stage.Kind == ItemKind.Task && stage.IsTerminal);
        await db.WorkItems.Where(card => card.ProjectId == 1 && numbers.Contains(card.Number))
            .ExecuteUpdateAsync(update => update.SetProperty(card => card.StageId, done.Id));
    }

    // BR-21：有 task 且全部完成的故事，可以從進行中直接移到終點。
    [Fact]
    public async Task Story_WithAllTasksDone_CanMoveStraightToTerminal()
    {
        using var app = new TestApp();
        using var client = await app.Login();
        await SetTasksDone(app, 5, 6, 7);
        var board = await Board(client);
        var story = Card(board, 3);
        Assert.Equal(Stage(board, "Story", 1), Id(story, "stageId"));
        var finished = await Move(client, story, Stage(board, "Story", 4));
        Assert.Equal(Stage(board, "Story", 4), Id(finished, "stageId"));
    }

    // BR-21：還有 task 沒完成就不能結束故事。
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Story_WithUnfinishedTask_CannotFinish(bool someDone)
    {
        using var app = new TestApp();
        using var client = await app.Login();
        if (someDone) await SetTasksDone(app, 5, 6);
        var board = await Board(client);
        var story = Card(board, 3);
        await Error(await client.PostAsJsonAsync(MoveUrl(story), MoveBody(story, Stage(board, "Story", 4))), 409, "children_not_done");
        var after = await Detail(client, story);
        Assert.Equal(Id(story, "stageId"), Id(after, "stageId"));
        Assert.Equal(Id(story, "version"), Id(after, "version"));
    }

    // BR-21：沒有 task 的故事不能跳過階段，只能走設定好的路徑。
    [Fact]
    public async Task Story_WithoutTasks_CannotSkipStages()
    {
        using var app = new TestApp();
        using var client = await app.Login();
        var board = await Board(client);
        var story = Card(board, 1);
        var response = await client.PostAsJsonAsync(MoveUrl(story), MoveBody(story, Stage(board, "Story", 4)));
        await Error(response, 409, "transition_not_allowed");
        var allowed = JsonNode.Parse(await response.Content.ReadAsStringAsync())!["allowedStages"]!.AsArray();
        Assert.Equal(Stage(board, "Story", 1), Assert.Single(allowed)!.GetValue<int>());
        Assert.Equal(Id(story, "stageId"), Id(await Detail(client, story), "stageId"));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public async Task Move_AssignToMember_SetsAssigneeOnCardAndBoard(int userId)
    {
        using var app = new TestApp();
        using var client = await app.Login();
        var board = await Board(client);
        var moved = await Json(await client.PostAsJsonAsync(MoveUrl(Card(board, 7)),
            MoveBody(Card(board, 7), Stage(board, "Task", 1), assigneeId: userId)));
        Assert.Equal(userId, Id(moved, "assigneeId"));
        Assert.Equal(userId, Id(Card(await Board(client), 7), "assigneeId"));
    }

    [Theory]
    [InlineData(3)]
    [InlineData(4)]
    [InlineData(9999)]
    public async Task Move_AssignToViewerOrNonMember_Returns400AndCardUnchanged(int userId)
    {
        using var app = new TestApp();
        using var client = await app.Login();
        var board = await Board(client);
        var card = Card(board, 7);
        await Error(await client.PostAsJsonAsync(MoveUrl(card),
            MoveBody(card, Stage(board, "Task", 1), assigneeId: userId)), 400, "validation_failed");
        var after = await Detail(client, card);
        Assert.Equal(Id(card, "stageId"), Id(after, "stageId"));
        Assert.Equal(Id(card, "version"), Id(after, "version"));
        Assert.Null(after["assigneeId"]);
    }

    [Fact]
    public async Task Move_WithoutAssigneeId_KeepsAssignee()
    {
        using var app = new TestApp();
        using var client = await app.Login();
        var board = await Board(client);
        var card = await Json(await client.PostAsJsonAsync(MoveUrl(Card(board, 7)),
            MoveBody(Card(board, 7), Stage(board, "Task", 1), assigneeId: 2)));
        var moved = await Move(client, card, Stage(board, "Task", 0));
        Assert.Equal(Stage(board, "Task", 0), Id(moved, "stageId"));
        Assert.Equal(2, Id(moved, "assigneeId"));
    }

    [Fact]
    public async Task Move_AssigneeIdZero_Unassigns()
    {
        using var app = new TestApp();
        using var client = await app.Login();
        var board = await Board(client);
        var card = await Json(await client.PostAsJsonAsync(MoveUrl(Card(board, 7)),
            MoveBody(Card(board, 7), Stage(board, "Task", 1), assigneeId: 2)));
        var moved = await Json(await client.PostAsJsonAsync(MoveUrl(card),
            MoveBody(card, Stage(board, "Task", 0), assigneeId: 0)));
        Assert.Null(moved["assigneeId"]);
        Assert.Null(Card(await Board(client), 7)["assigneeId"]);
    }

    // 移動時選「整張直接做」：提案沒有 task，但衝突照樣列出，核准後也不會長出子卡。
    [Fact]
    public async Task Move_SplitTasksFalse_ProposalHasNoTasksButStillListsConflicts()
    {
        using var app = new TestApp();
        using var client = await app.Login();
        var board = await Board(client);
        var story = Card(board, 1);
        var reportDecision = (await Json(await client.GetAsync("/api/projects/1/knowledge"))).AsArray()
            .Single(entry => entry!["title"]!.ToString() == "報表只做手動匯出")!;
        var moved = await Json(await client.PostAsJsonAsync(MoveUrl(story),
            MoveBody(story, Stage(board, "Story", 1), splitTasks: false)));
        var run = await Wait(client, Id((await Detail(client, moved))["runs"]![0]!));
        Assert.False(run["splitTasks"]!.GetValue<bool>());
        Assert.Empty(run["proposal"]!["tasks"]!.AsArray());
        Assert.Contains(run["proposal"]!["conflicts"]!.AsArray(),
            conflict => Id(conflict!, "knowledgeId") == Id(reportDecision));
        var approved = await Json(await client.PostAsJsonAsync($"/api/projects/1/runs/{Id(run)}/approve", Approval(moved, run)));
        Assert.Empty((await Detail(client, approved))["children"]!.AsArray());
    }

    [Fact]
    public async Task Move_SplitTasksDefault_ProposalListsTasksFromDescription()
    {
        using var app = new TestApp();
        using var client = await app.Login();
        var board = await Board(client);
        var moved = await Move(client, Card(board, 1), Stage(board, "Story", 1));
        var run = await Wait(client, Id((await Detail(client, moved))["runs"]![0]!));
        Assert.True(run["splitTasks"]!.GetValue<bool>());
        Assert.Equal(2, run["proposal"]!["tasks"]!.AsArray().Count);
    }
}

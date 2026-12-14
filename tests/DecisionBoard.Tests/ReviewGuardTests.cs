using System.Net.Http.Json;
using System.Text.Json.Nodes;
using DecisionBoard.Api.Domain;
using static DecisionBoard.Tests.ManagementApiTests;
using static DecisionBoard.Tests.TestSupport;

namespace DecisionBoard.Tests;

// 核對的邊界：沒有說明就不能核對、流程改掉後的晚到結果不動卡片、離開過的舊報告不再出現。
public class ReviewGuardTests
{
    private const string Root = "/api/projects/1/";

    private static Review Pass => new(true, "符合目前的決定", []);

    private static async Task<int> ReviewerId(HttpClient client) =>
        Id((await Json(await client.GetAsync(Root + "agents"))).AsArray()
            .Single(agent => agent!["mode"]!.ToString() == "Review")!);

    private static JsonNode TaskStage(JsonNode flow, int order) => flow["stages"]!.AsArray()
        .Single(stage => stage!["kind"]!.ToString() == "Task" && Id(stage, "order") == order)!;

    private static Task Bind(HttpClient client, int order, int? agentId) => Bind(client, "Task", order, agentId);

    private static Task BindStory(HttpClient client, int order, int? agentId) => Bind(client, "Story", order, agentId);

    private static async Task Bind(HttpClient client, string kind, int order, int? agentId)
    {
        var flow = await Workflow(client);
        var stage = flow["stages"]!.AsArray()
            .Single(stage => stage!["kind"]!.ToString() == kind && Id(stage, "order") == order)!;
        stage["agentId"] = agentId;
        stage["requiresApproval"] = agentId.HasValue;
        await Json(await client.PutAsJsonAsync(Root + "workflow", flow));
    }

    // BR-13：剛建立的卡片還沒有做的內容，起點不能綁核對決定的 Agent。
    [Fact]
    public async Task Workflow_InitialStageBoundToReviewer_IsRejected()
    {
        using var app = new TestApp();
        using var client = await app.Login();
        var flow = await Workflow(client);
        TaskStage(flow, 0)["agentId"] = await ReviewerId(client);
        var response = await client.PutAsJsonAsync(Root + "workflow", flow);
        await Error(response, 422, "workflow_invalid");
        Assert.Contains("起點", await response.Content.ReadAsStringAsync());
        Assert.Equal(Id(flow, "version"), Id(await Workflow(client), "version"));
    }

    // BR-16：使用中的 Agent 改用途，會繞過起點的檢查，也會讓進行中的工作換一種做法。
    [Fact]
    public async Task Agent_InUse_CannotChangeModeButUnusedCan()
    {
        using var app = new TestApp();
        using var client = await app.Login();
        var used = await ReviewerId(client);
        object Body(string name, string mode) =>
            new { name, instructions = "指引", mode, allowCreateTasks = false, skillIds = Array.Empty<int>() };
        await Error(await client.PutAsJsonAsync(Root + "agents/" + used, Body("驗收檢查員", "Plan")), 409, "agent_in_use");
        Assert.Equal(used, await ReviewerId(client));
        await Json(await client.PutAsJsonAsync(Root + "agents/" + used, Body("改名可以", "Review")));
        var spare = await Json(await client.PostAsJsonAsync(Root + "agents", Body("備用", "Plan")));
        var changed = await Json(await client.PutAsJsonAsync(Root + "agents/" + Id(spare), Body("備用", "Review")));
        Assert.Equal("Review", changed["mode"]!.ToString());
    }

    // Agent 解除綁定後可以換用途；先前做過的工作仍要照當時的用途顯示。
    [Fact]
    public async Task Run_KeepsItsPurposeAfterAgentChangesMode()
    {
        using var app = new TestApp { Provider = PassingReviewer() };
        using var client = await app.Login();
        var board = await Board(client);
        var (item, _) = await SubmitForReview(client, Card(board, 6), Stage(board, "Task", 2));
        var reviewer = await ReviewerId(client);
        await Bind(client, 2, null);
        await BindStory(client, 2, null);
        await Json(await client.PutAsJsonAsync(Root + "agents/" + reviewer, new
        {
            name = "改做整理", instructions = "指引", mode = "Plan", allowCreateTasks = false, skillIds = Array.Empty<int>()
        }));
        Assert.Equal("Review", (await Detail(client, item))["runs"]![0]!["mode"]!.ToString());
        var back = await Move(client, item, Stage(board, "Task", 2));
        Assert.Equal("Review", (await Board(client))["latestRuns"]!.AsArray()
            .Single(latest => Id(latest!, "workItemId") == Id(back))!["mode"]!.ToString());
    }

    // BR-22：階段後來才改成核對，停在上面的卡片沒有說明，重跑也不能核對。
    [Fact]
    public async Task Retry_InStageLaterBoundToReviewer_WithoutNoteReturns400AndCreatesNoRun()
    {
        using var app = new TestApp { Provider = PassingReviewer() };
        using var client = await app.Login();
        var card = Card(await Board(client), 6);
        await Bind(client, 1, await ReviewerId(client));
        await Error(await client.PostAsJsonAsync($"{Root}work-items/{Id(card)}/runs", new { }), 400, "validation_failed");
        var after = await Detail(client, card);
        Assert.Empty(after["runs"]!.AsArray());
        Assert.Equal(Id(card, "version"), Id(after, "version"));
    }

    // BR-22：連續兩個核對階段沿用同一份說明。
    [Fact]
    public async Task Review_ChainedStages_CarryTheSameNoteForward()
    {
        using var app = new TestApp { Provider = PassingReviewer() };
        using var client = await app.Login();
        var board = await Board(client);
        await Bind(client, 3, await ReviewerId(client));
        await SubmitForReview(client, Card(board, 6), Stage(board, "Task", 2));
        var runs = (await Detail(client, Card(board, 6)))["runs"]!.AsArray();
        Assert.Equal(2, runs.Count);
        var second = await Settled(client, runs.Max(run => Id(run!)));
        Assert.Equal(Stage(board, "Task", 3), Id(second, "stageId"));
        Assert.Equal(DefaultNote, second["note"]!.ToString());
        Assert.Equal("Approved", second["status"]!.ToString());
    }

    // BR-22：不符要退回可以重做的階段，不能退到前一個核對階段又自動重跑。
    [Fact]
    public async Task Review_RejectedInSecondReviewStage_ReturnsToWorkingStage()
    {
        var calls = 0;
        var ai = new ControlledAi
        {
            Review = (input, _) => Task.FromResult(Interlocked.Increment(ref calls) == 1
                ? Pass
                : new Review(false, "不符", [new(input.Knowledge[0].Id, input.Knowledge[0].Body, "說明")]))
        };
        using var app = new TestApp { Provider = ai };
        using var client = await app.Login();
        var board = await Board(client);
        await Bind(client, 3, await ReviewerId(client));
        var flow = await Workflow(client);
        foreach (var order in new[] { 1, 2 })
            if (!flow["transitions"]!.AsArray().Any(path => path!["fromKey"]!.ToString() == TaskStage(flow, 3)["key"]!.ToString()
                && path["toKey"]!.ToString() == TaskStage(flow, order)["key"]!.ToString()))
                flow["transitions"]!.AsArray().Add(new JsonObject
                {
                    ["fromKey"] = TaskStage(flow, 3)["key"]!.ToString(), ["toKey"] = TaskStage(flow, order)["key"]!.ToString()
                });
        await Json(await client.PutAsJsonAsync(Root + "workflow", flow));
        await SubmitForReview(client, Card(board, 6), Stage(board, "Task", 2));
        var last = (await Detail(client, Card(board, 6)))["runs"]!.AsArray().Max(run => Id(run!));
        Assert.Equal("Rejected", (await Settled(client, last))["status"]!.ToString());
        var after = await Detail(client, Card(board, 6));
        Assert.Equal(Stage(board, "Task", 1), Id(after, "stageId"));
        Assert.Equal(2, after["runs"]!.AsArray().Count);
        Assert.Equal(2, calls);
    }

    // BR-05：核對途中階段改成不核對、換了 Agent，或換掉又換回來，晚到的結果都作廢，卡片不動。
    [Theory]
    [InlineData("解除")]
    [InlineData("換人")]
    [InlineData("換掉又換回來")]
    public async Task Review_StageReboundWhileRunning_LateResultIsStaleAndCardStays(string change)
    {
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var ai = new ControlledAi
        {
            Review = async (_, token) =>
            {
                started.TrySetResult();
                await gate.Task.WaitAsync(token);
                return Pass;
            }
        };
        using var app = new TestApp { Provider = ai };
        using var client = await app.Login();
        var board = await Board(client);
        var moved = await Move(client, Card(board, 6), Stage(board, "Task", 2), DefaultNote);
        await started.Task.WaitAsync(TimeSpan.FromSeconds(10));
        var original = await ReviewerId(client);
        var agent = change != "解除"
            ? Id(await Json(await client.PostAsJsonAsync(Root + "agents",
                new { name = "另一位", instructions = "指引", mode = "Review", allowCreateTasks = false, skillIds = Array.Empty<int>() })))
            : (int?)null;
        await Bind(client, 2, agent);
        if (change == "換掉又換回來") await Bind(client, 2, original);
        gate.SetResult();
        var run = await Settled(client, Id((await Detail(client, moved))["runs"]![0]!));
        Assert.Equal("Stale", run["status"]!.ToString());
        Assert.Null(run["review"]);
        var after = await Detail(client, moved);
        Assert.Equal(Id(moved, "stageId"), Id(after, "stageId"));
        Assert.Equal(Id(moved, "version"), Id(after, "version"));
    }

    // BR-11：核對只看最近一次；更早那次通過，不能擋住這次失敗後的重新核對。
    [Fact]
    public async Task Retry_AfterNewReviewFailed_IsAllowedDespiteEarlierPass()
    {
        var calls = 0;
        var ai = new ControlledAi
        {
            Review = (_, _) => Interlocked.Increment(ref calls) == 2
                ? Task.FromException<Review>(new InvalidOperationException("替身故障"))
                : Task.FromResult(Pass)
        };
        using var app = new TestApp { Provider = ai };
        using var client = await app.Login();
        var board = await Board(client);
        var (passed, _) = await SubmitForReview(client, Card(board, 6), Stage(board, "Task", 2), "第一次的說明");
        var (again, failed) = await SubmitForReview(client, passed, Stage(board, "Task", 2), "第二次的說明");
        Assert.Equal("Failed", failed["status"]!.ToString());
        var retry = await Settled(client, Id(await Json(await client.PostAsJsonAsync($"{Root}work-items/{Id(again)}/runs", new { }))));
        Assert.Equal("第二次的說明", retry["note"]!.ToString());
        Assert.Equal("Approved", retry["status"]!.ToString());
        Assert.Equal(Stage(board, "Task", 3), Id(await Detail(client, again), "stageId"));
    }

    // BR-04：同一個階段換了用途，整理需求的同意不能當成核對通過，反過來也一樣。
    [Fact]
    public async Task Clearance_DoesNotCarryOverWhenStageChangesPurpose()
    {
        using var app = new TestApp { Provider = PassingReviewer() };
        using var client = await app.Login();
        var board = await Board(client);
        var (item, run) = await Propose(client);
        item = await Json(await client.PostAsJsonAsync($"{Root}runs/{Id(run)}/approve", Approval(item, run)));
        var planner = Id(run, "agentId");
        await BindStory(client, 1, await ReviewerId(client));
        await BindStory(client, 2, null);
        await Error(await client.PostAsJsonAsync($"{Root}work-items/{Id(item)}/move",
            MoveBody(item, Stage(board, "Story", 2))), 409, "approval_required");
        var task = (await SubmitForReview(client, Card(board, 6), Stage(board, "Task", 2))).Item;
        await Bind(client, 2, planner);
        var back = await Move(client, task, Stage(board, "Task", 2));
        Assert.Equal("Plan", (await Board(client))["latestRuns"]!.AsArray()
            .Single(latest => Id(latest!, "workItemId") == Id(back))!["mode"]!.ToString());
    }

    // 離開過就不再是「這次移動的結果」：繞一圈回到同一欄，舊報告只留在歷史裡。
    [Fact]
    public async Task Board_Reviews_DoNotReappearWhenCardReturnsToSameStage()
    {
        using var app = new TestApp();
        using var client = await app.Login();
        var board = await Board(client);
        var (item, run) = await SubmitForReview(client, Card(board, 8), Stage(board, "Task", 2), "已在付款頁加上信用卡選項");
        Assert.Equal(Stage(board, "Task", 1), Id(item, "stageId"));
        Assert.Single((await Board(client))["reviews"]!.AsArray());
        var back = await Move(client, await Move(client, item, Stage(board, "Task", 0)), Stage(board, "Task", 1));
        Assert.Empty((await Board(client))["reviews"]!.AsArray());
        var kept = (await Detail(client, back))["runs"]!.AsArray().Single(saved => Id(saved!) == Id(run))!;
        Assert.Null(kept["movedToStageId"]);
        Assert.False(kept["review"]!["passed"]!.GetValue<bool>());
    }
}

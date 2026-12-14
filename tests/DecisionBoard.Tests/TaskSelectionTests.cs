using System.Net.Http.Json;
using System.Text.Json.Nodes;
using static DecisionBoard.Tests.TestSupport;

namespace DecisionBoard.Tests;

// BR-24：同意時只建立人勾選的 task，序號從 0 開始，對應建議清單的順序。
public class TaskSelectionTests
{
    // 種子故事 #2 的描述有三行條列，示範檢查員會拆成三張 task，並和「新增訂單只需要儲存」衝突。
    private static async Task<(JsonNode Item, JsonNode Run)> ProposeDraftStory(HttpClient client)
    {
        var board = await Board(client);
        var item = await Move(client, Card(board, 2), Stage(board, "Story", 1));
        var run = await Wait(client, Id((await Detail(client, item))["runs"]![0]!));
        Assert.Equal(3, run["proposal"]!["tasks"]!.AsArray().Count);
        Assert.NotEmpty(run["proposal"]!["conflicts"]!.AsArray());
        return (item, run);
    }

    private static JsonObject Request(JsonNode item, JsonNode run, int[]? tasks)
    {
        var body = new JsonObject
        {
            ["version"] = Id(item, "version"),
            ["resolutions"] = new JsonArray(run["proposal"]!["conflicts"]!.AsArray().Select(conflict =>
                (JsonNode)new JsonObject { ["knowledgeId"] = Id(conflict!, "knowledgeId"), ["action"] = "supersede" }).ToArray())
        };
        if (tasks is not null) body["tasks"] = new JsonArray(tasks.Select(index => (JsonNode)JsonValue.Create(index)!).ToArray());
        return body;
    }

    private static async Task<int> DecisionCount(HttpClient client) =>
        (await Json(await client.GetAsync("/api/projects/1/knowledge"))).AsArray().Count;

    [Fact]
    public async Task Approve_WithSelectedIndexes_CreatesOnlyThoseTasksStartingFromZero()
    {
        using var app = new TestApp();
        using var client = await app.Login();
        var (item, run) = await ProposeDraftStory(client);
        var proposed = run["proposal"]!["tasks"]!.AsArray().Select(task => task!["title"]!.ToString()).ToList();
        await Json(await client.PostAsJsonAsync($"/api/projects/1/runs/{Id(run)}/approve", Request(item, run, [0, 2])));
        var children = (await Detail(client, item))["children"]!.AsArray().Select(child => child!["title"]!.ToString());
        Assert.Equal([proposed[0], proposed[2]], children);
    }

    [Fact]
    public async Task Approve_WithEmptySelection_CreatesNoTasksButStillRecordsDecision()
    {
        using var app = new TestApp();
        using var client = await app.Login();
        var (item, run) = await ProposeDraftStory(client);
        var before = await DecisionCount(client);
        var approved = await Json(await client.PostAsJsonAsync($"/api/projects/1/runs/{Id(run)}/approve", Request(item, run, [])));
        Assert.Empty((await Detail(client, approved))["children"]!.AsArray());
        Assert.Equal(before + 1, await DecisionCount(client));
        Assert.Equal("Approved", (await Wait(client, Id(run), "Approved"))["status"]!.ToString());
    }

    [Fact]
    public async Task Approve_WithoutTasksField_CreatesAllTasks()
    {
        using var app = new TestApp();
        using var client = await app.Login();
        var (item, run) = await ProposeDraftStory(client);
        await Json(await client.PostAsJsonAsync($"/api/projects/1/runs/{Id(run)}/approve", Request(item, run, null)));
        Assert.Equal(3, (await Detail(client, item))["children"]!.AsArray().Count);
    }

    [Theory]
    [InlineData("0,0")]
    [InlineData("0,1,1")]
    [InlineData("3")]
    [InlineData("-1")]
    [InlineData("0,5")]
    public async Task Approve_WithDuplicateOrOutOfRangeIndex_Returns400AndWritesNothing(string indexes)
    {
        using var app = new TestApp();
        using var client = await app.Login();
        var (item, run) = await ProposeDraftStory(client);
        var before = await DecisionCount(client);
        var conflictId = Id(run["proposal"]!["conflicts"]![0]!, "knowledgeId");
        var oldDecision = (await Json(await client.GetAsync("/api/projects/1/knowledge"))).AsArray()
            .Single(entry => Id(entry!) == conflictId)!;
        await Error(await client.PostAsJsonAsync($"/api/projects/1/runs/{Id(run)}/approve",
            Request(item, run, indexes.Split(',').Select(int.Parse).ToArray())), 400, "validation_failed");
        Assert.Equal("AwaitingApproval", (await Wait(client, Id(run)))["status"]!.ToString());
        Assert.Equal(before, await DecisionCount(client));
        var after = await Detail(client, item);
        Assert.Empty(after["children"]!.AsArray());
        Assert.Equal(Id(item, "version"), Id(after, "version"));
        var unchanged = (await Json(await client.GetAsync("/api/projects/1/knowledge"))).AsArray()
            .Single(entry => Id(entry!) == conflictId)!;
        Assert.Equal(oldDecision.ToJsonString(), unchanged.ToJsonString());
        Assert.Null(unchanged["supersededById"]);
    }
}

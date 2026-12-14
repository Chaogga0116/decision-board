using System.Net.Http.Json;
using System.Text.Json.Nodes;
using static DecisionBoard.Tests.TestSupport;

namespace DecisionBoard.Tests;

public class BoardLatestRunTests
{
    private static JsonArray LatestRuns(JsonNode board) => board["latestRuns"]!.AsArray();

    [Fact]
    public async Task Board_ListsLatestRunOfCurrentStageAndContent()
    {
        using var app = new TestApp();
        using var client = await app.Login();
        var created = await Create(client);
        Assert.Empty(LatestRuns(await Board(client)));
        var (item, run) = await Propose(client);
        var entry = Assert.Single(LatestRuns(await Board(client)));
        Assert.Equal(Id(item), entry!["workItemId"]!.GetValue<int>());
        Assert.Equal("AwaitingApproval", entry["status"]!.GetValue<string>());
        Assert.Equal("AwaitingApproval", run["status"]!.GetValue<string>());
        Assert.NotEqual(Id(created), Id(item));
    }

    [Fact]
    public async Task Board_DropsOldRunStatusAfterContentChanges()
    {
        using var app = new TestApp();
        using var client = await app.Login();
        var (item, _) = await Propose(client);
        Assert.Single(LatestRuns(await Board(client)));
        // BR-05：內容改過後舊建議變成過期，而且不屬於目前內容版本，看板不該再標出它。
        await Json(await client.PatchAsJsonAsync($"/api/projects/1/work-items/{Id(item)}", new
        {
            version = Id(item, "version"), title = "報表匯出", description = "報表改成每天自動寄送。"
        }));
        Assert.Empty(LatestRuns(await Board(client)));
    }
}

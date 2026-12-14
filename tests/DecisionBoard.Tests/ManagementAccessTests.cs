using System.Net.Http.Json;
using System.Text.Json.Nodes;
using DecisionBoard.Api.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using static DecisionBoard.Tests.TestSupport;
using static DecisionBoard.Tests.ManagementApiTests;

namespace DecisionBoard.Tests;

public class ManagementAccessTests
{
    private static readonly (string Method, string Path)[] Operations =
    [
        ("GET", "workflow"), ("PUT", "workflow"), ("GET", "agents"), ("POST", "agents"),
        ("PUT", "agents/1"), ("DELETE", "agents/1"), ("GET", "skills"), ("POST", "skills"),
        ("PUT", "skills/1"), ("DELETE", "skills/1"), ("POST", "knowledge"), ("GET", "knowledge/gaps")
    ];

    private static object Body(string path, JsonNode flow) => path switch
    {
        "workflow" => flow,
        "knowledge" => new { title = "新決定", body = "新內容" },
        _ => new { name = "新設定", instructions = "指示", allowCreateTasks = true, skillIds = Array.Empty<int>() }
    };

    private static Task<HttpResponseMessage> Send(HttpClient client, string method, string path, object body) =>
        client.SendAsync(new HttpRequestMessage(new HttpMethod(method), Root + path)
        {
            Content = method is "PUT" or "POST" ? JsonContent.Create(body) : null
        });

    public static IEnumerable<object?[]> RoleCases() =>
        from operation in Operations
        from identity in new (string? User, int Status)[] { ("zhe", 403), ("mei", 403), ("ming", 404), (null, 401) }
        select new object?[] { operation.Method, operation.Path, identity.User, identity.Status };

    [Theory]
    [MemberData(nameof(RoleCases))]
    public async Task AllNewApisEnforceRoles(string method, string path, string? user, int expected)
    {
        using var app = new TestApp();
        using var owner = await app.Login();
        var flow = await Workflow(owner);
        using var client = user is null ? app.CreateClient(new() { AllowAutoRedirect = false }) : await app.Login(user);
        var response = await Send(client, method, path, Body(path, flow));
        if (path == "knowledge/gaps" && expected == 403) await Json(response);
        else await Error(response, expected, expected switch
        {
            401 => "unauthorized", 403 => "forbidden", _ => "not_found"
        });
        Assert.Equal(flow.ToJsonString(), (await Workflow(owner)).ToJsonString());
        Assert.Equal(2, (await Json(await owner.GetAsync(Root + "agents"))).AsArray().Count);
        Assert.Equal(3, (await Json(await owner.GetAsync(Root + "skills"))).AsArray().Count);
        Assert.Equal(4, (await Json(await owner.GetAsync(Root + "knowledge"))).AsArray().Count);
    }

    [Fact]
    public async Task ForeignIdsAreRejectedAccordingToEachContract()
    {
        using var app = new TestApp();
        using var client = await app.Login();
        using var other = await app.Login("ming");
        var agents = await Json(await other.GetAsync("/api/projects/2/agents"));
        var skills = await Json(await other.GetAsync("/api/projects/2/skills"));
        foreach (var (resource, id) in new[] { ("agents", Id(agents[0]!)), ("skills", Id(skills[0]!)) })
        {
            var body = Body(resource, new JsonObject());
            await Error(await client.PutAsJsonAsync(Root + resource + "/" + id, body), 404, "not_found");
            await Error(await client.DeleteAsync(Root + resource + "/" + id), 404, "not_found");
        }
        var before = await Workflow(client);
        var foreign = await Json(await other.GetAsync("/api/projects/2/workflow"));
        var invalid = before.DeepClone();
        invalid["stages"]![0]!["id"] = Id(foreign["stages"]![0]!);
        await Error(await client.PutAsJsonAsync(Root + "workflow", invalid), 422, "workflow_invalid");
        using var scope = app.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<BoardDb>();
        var question = new DecisionBoard.Api.Domain.QaRecord { ProjectId = 2, UserId = 4, Question = "外部問題" };
        db.QaRecords.Add(question);
        await db.SaveChangesAsync();
        await Error(await client.PostAsJsonAsync(Root + "knowledge", new
        {
            title = "新決定", body = "新內容", resolvesQuestionId = question.Id
        }), 404, "not_found");
        Assert.Equal(before.ToJsonString(), (await Workflow(client)).ToJsonString());
        Assert.Equal(4, (await Json(await client.GetAsync(Root + "knowledge"))).AsArray().Count);
    }
}

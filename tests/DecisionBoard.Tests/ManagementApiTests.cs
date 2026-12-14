using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using DecisionBoard.Api.Domain;
using DecisionBoard.Api.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using static DecisionBoard.Tests.TestSupport;

namespace DecisionBoard.Tests;

public class ManagementApiTests
{
    internal const string Root = "/api/projects/1/";

    internal static async Task<JsonNode> Workflow(HttpClient client) =>
        await Json(await client.GetAsync(Root + "workflow"));

    [Theory]
    [InlineData("Story")]
    [InlineData("Task")]
    public async Task Workflow_AgentOnInitialStageRunsForNewCards(string kind)
    {
        using var app = new TestApp();
        using var client = await app.Login();
        var flow = await Workflow(client);
        var start = flow["stages"]!.AsArray().Single(s => s!["kind"]!.ToString() == kind &&
            s["isInitial"]!.GetValue<bool>())!;
        start["agentId"] = 1;
        await Json(await client.PutAsJsonAsync(Root + "workflow", flow));
        JsonNode item;
        if (kind == "Story") item = await Create(client);
        else
        {
            var (parent, proposal) = await Propose(client);
            await Json(await client.PostAsJsonAsync(Root + $"runs/{Id(proposal)}/approve", Approval(parent, proposal)));
            var parentDetail = await Json(await client.GetAsync(Root + $"work-items/{Id(parent)}"));
            item = parentDetail["children"]![0]!;
        }
        var detail = await Json(await client.GetAsync(Root + $"work-items/{Id(item)}"));
        var run = Assert.Single(detail["runs"]!.AsArray())!;
        Assert.Equal(1, Id(run, "agentId"));
        await Wait(client, Id(run));
    }

    [Fact]
    public async Task Workflow_NewPathAndAgentAreUsed()
    {
        using var app = new TestApp();
        using var client = await app.Login();
        var agent = await Json(await client.PostAsJsonAsync(Root + "agents", new
        {
            name = "新分析師", instructions = "整理需求", allowCreateTasks = false, skillIds = Array.Empty<int>()
        }));
        var flow = await Workflow(client);
        var start = flow["stages"]!.AsArray().Single(s => s!["kind"]!.ToString() == "Story" &&
            s["isInitial"]!.GetValue<bool>())!;
        var end = flow["stages"]!.AsArray().Single(s => s!["kind"]!.ToString() == "Story" &&
            s["isTerminal"]!.GetValue<bool>())!;
        foreach (var existingStage in flow["stages"]!.AsArray().Where(stage => stage!["kind"]!.ToString() == "Story" &&
            !stage["isInitial"]!.GetValue<bool>()))
            existingStage!["order"] = Id(existingStage, "order") + 1;
        flow["stages"]!.AsArray().Add(new JsonObject
        {
            ["key"] = "new", ["kind"] = "Story", ["name"] = "新分析", ["order"] = 1,
            ["isInitial"] = false, ["isTerminal"] = false, ["agentId"] = Id(agent), ["requiresApproval"] = false
        });
        flow["transitions"]!.AsArray().Add(new JsonObject { ["fromKey"] = start["key"]!.ToString(), ["toKey"] = "new" });
        flow["transitions"]!.AsArray().Add(new JsonObject { ["fromKey"] = "new", ["toKey"] = end["key"]!.ToString() });
        var saved = await Json(await client.PutAsJsonAsync(Root + "workflow", flow));
        Assert.Equal(Id(flow, "version") + 1, Id(saved, "version"));
        var stage = saved["stages"]!.AsArray().Single(s => s!["name"]!.ToString() == "新分析")!;
        var item = await Move(client, await Create(client), Id(stage));
        var detail = await Json(await client.GetAsync(Root + $"work-items/{Id(item)}"));
        var run = await Wait(client, Id(detail["runs"]![0]!));
        Assert.Equal(Id(agent), Id(run, "agentId"));
        Assert.Empty(run["proposal"]!["tasks"]!.AsArray());
        await Move(client, item, Id(end));
    }

    [Fact]
    public async Task Workflow_UsedStageAndStaleVersionRejectWithoutChanges()
    {
        using var app = new TestApp();
        using var client = await app.Login();
        var before = await Workflow(client);
        var flow = before.DeepClone();
        var old = flow["stages"]!.AsArray().Single(s => s!["kind"]!.ToString() == "Story" &&
            s["isInitial"]!.GetValue<bool>())!;
        old["id"] = null;
        var response = await client.PutAsJsonAsync(Root + "workflow", flow);
        await Error(response, 409, "stage_in_use");
        var problem = JsonNode.Parse(await response.Content.ReadAsStringAsync())!;
        Assert.Equal("Todo", problem["stages"]![0]!["name"]!.ToString());
        Assert.Equal(2, Id(problem["stages"]![0]!, "count"));
        Assert.Equal(before.ToJsonString(), (await Workflow(client)).ToJsonString());
        flow = before.DeepClone();
        flow["version"] = 0;
        await Error(await client.PutAsJsonAsync(Root + "workflow", flow), 409, "version_conflict");
        Assert.Equal(before.ToJsonString(), (await Workflow(client)).ToJsonString());
    }

    [Fact]
    public async Task Workflow_TwoOwnersOnlyOneCanSave()
    {
        using var app = new TestApp();
        using var client = await app.Login();
        using (var scope = app.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<BoardDb>();
            await db.ProjectMembers.Where(m => m.ProjectId == 1 && m.UserId == 2)
                .ExecuteUpdateAsync(update => update.SetProperty(m => m.Role, Role.Owner));
        }
        using var second = await app.Login("zhe");
        var flow = await Workflow(client);
        var results = await Task.WhenAll(client.PutAsJsonAsync(Root + "workflow", flow),
            second.PutAsJsonAsync(Root + "workflow", flow));
        Assert.Single(results, result => result.StatusCode == HttpStatusCode.OK);
        await Error(results.Single(result => result.StatusCode != HttpStatusCode.OK), 409, "version_conflict");
        Assert.Equal(Id(flow, "version") + 1, Id(await Workflow(client), "version"));
    }

    [Theory]
    [InlineData("agents", "agent_in_use")]
    [InlineData("skills", "skill_in_use")]
    public async Task Management_InUseRejectsAndCrudPersists(string resource, string code)
    {
        using var app = new TestApp();
        using var client = await app.Login();
        var before = await Json(await client.GetAsync(Root + resource));
        await Error(await client.DeleteAsync(Root + resource + "/" + Id(before[0]!)), 409, code);
        Assert.Equal(before.ToJsonString(), (await Json(await client.GetAsync(Root + resource))).ToJsonString());
        var body = new { name = "新增設定", instructions = "指示內容", allowCreateTasks = true, skillIds = new[] { 1 } };
        var created = await Json(await client.PostAsJsonAsync(Root + resource, body));
        var updated = await Json(await client.PutAsJsonAsync(Root + resource + "/" + Id(created),
            new { name = "改名", instructions = "新指示", allowCreateTasks = false, skillIds = Array.Empty<int>() }));
        Assert.Equal("改名", updated["name"]!.ToString());
        Assert.Equal("新指示", updated["instructions"]!.ToString());
        if (resource == "agents")
        {
            Assert.False(updated["allowCreateTasks"]!.GetValue<bool>());
            Assert.Empty(updated["skillIds"]!.AsArray());
            Assert.Equal(1, Assert.Single(created["skillIds"]!.AsArray())!.GetValue<int>());
        }
        await Json(await client.DeleteAsync(Root + resource + "/" + Id(created)));
        Assert.Equal(before.ToJsonString(), (await Json(await client.GetAsync(Root + resource))).ToJsonString());
    }

    [Theory]
    [InlineData("agents")]
    [InlineData("skills")]
    public async Task Management_InvalidDuplicateLimitAndForeignIdsLeaveDataUnchanged(string resource)
    {
        using var app = new TestApp();
        using var client = await app.Login();
        var before = await Json(await client.GetAsync(Root + resource));
        var first = before[0]!;
        foreach (var (name, instructions) in new[] { (" ", "指示"), (new string('字', 51), "指示"),
            ("新設定", " "), ("新設定", new string('字', 4001)) })
        {
            var invalid = new { name, instructions, skillIds = Array.Empty<int>() };
            await Error(await client.PostAsJsonAsync(Root + resource, invalid), 400, "validation_failed");
            await Error(await client.PutAsJsonAsync(Root + resource + "/" + Id(first), invalid), 400, "validation_failed");
        }
        await Error(await client.PostAsJsonAsync(Root + resource,
            new { name = first["name"]!.ToString(), instructions = "指示", skillIds = Array.Empty<int>() }),
            409, "name_in_use");
        if (resource == "agents")
        {
            // 專案 2 自己的 Skill，專案 1 的 Agent 不能綁。
            using var other = await app.Login("ming");
            var foreignSkill = Id((await Json(await other.GetAsync("/api/projects/2/skills")))[0]!);
            foreach (var path in new[] { "agents", "agents/" + Id(first) })
            {
                var request = new { name = "跨專案", instructions = "指示", skillIds = new[] { foreignSkill } };
                await Error(path == "agents" ? await client.PostAsJsonAsync(Root + path, request) :
                    await client.PutAsJsonAsync(Root + path, request), 400, "validation_failed");
            }
        }
        Assert.Equal(before.ToJsonString(), (await Json(await client.GetAsync(Root + resource))).ToJsonString());
        for (var i = before.AsArray().Count; i < 20; i++)
            await Json(await client.PostAsJsonAsync(Root + resource,
                new { name = "設定" + i, instructions = "指示", skillIds = Array.Empty<int>() }));
        var full = await Json(await client.GetAsync(Root + resource));
        await Error(await client.PostAsJsonAsync(Root + resource,
            new { name = "超限", instructions = "指示", skillIds = Array.Empty<int>() }), 409, "limit_reached");
        await Error(await client.PutAsJsonAsync(Root + resource + "/" + Id(full[19]!),
            new { name = first["name"]!.ToString(), instructions = "指示", skillIds = Array.Empty<int>() }),
            409, "name_in_use");
        Assert.Equal(full.ToJsonString(), (await Json(await client.GetAsync(Root + resource))).ToJsonString());
    }
}

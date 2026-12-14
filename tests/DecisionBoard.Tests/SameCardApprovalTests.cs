using System.Net.Http.Json;
using System.Text.Json.Nodes;
using DecisionBoard.Api.Domain;
using DecisionBoard.Api.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using static DecisionBoard.Tests.TestSupport;

namespace DecisionBoard.Tests;

public class SameCardApprovalTests
{
    [Fact]
    public async Task ThreeEdits_ReplacePreviousDecisionsAndReuseTask()
    {
        using var app = new TestApp { LogLevel = "Information" };
        using var client = await app.Login();
        var (other, otherRun) = await Propose(client, "其他會員功能", "會員可以查看通知。");
        await Json(await client.PostAsJsonAsync($"/api/projects/1/runs/{Id(otherRun)}/approve",
            Approval(other, otherRun)));
        var (item, run) = await Propose(client, "會員可以改電話", "會員可以自己改電話。");
        var decisions = new List<int>();
        for (var revision = 0; revision < 4; revision++)
        {
            item = await Json(await client.PostAsJsonAsync($"/api/projects/1/runs/{Id(run)}/approve",
                Approval(item, run)));
            var knowledge = (await Json(await client.GetAsync("/api/projects/1/knowledge"))).AsArray();
            var own = knowledge.Where(entry => entry!["sourceWorkItemId"]?.GetValue<int>() == Id(item)).ToList();
            var current = Assert.Single(own, entry => entry!["supersededById"] is null)!;
            var currentId = Id(current);
            if (decisions.Count > 0)
            {
                Assert.Equal(currentId, Id(own.Single(entry => Id(entry!) == decisions[^1])!, "supersededById"));
                Assert.Contains(app.Logs.Messages, message => message.Contains($"同意工作 {Id(run)}") &&
                    message.EndsWith($"取代決定 {decisions[^1]}"));
            }
            decisions.Add(currentId);
            Assert.Single(knowledge, entry => entry!["sourceWorkItemId"]?.GetValue<int>() == Id(other) &&
                entry["supersededById"] is null);
            var detail = await Json(await client.GetAsync($"/api/projects/1/work-items/{Id(item)}"));
            Assert.Single(detail["children"]!.AsArray());
            if (revision == 3) break;
            item = await Json(await client.PatchAsJsonAsync($"/api/projects/1/work-items/{Id(item)}", new
            {
                version = Id(item, "version"), title = "會員可以改電話",
                description = $"會員可以自己改電話與地址。第 {revision + 1} 次調整。"
            }));
            run = await Wait(client, Id(await Json(await client.PostAsJsonAsync(
                $"/api/projects/1/work-items/{Id(item)}/runs", new { }))));
        }
        var answer = await Json(await client.PostAsJsonAsync("/api/projects/1/ask",
            new { question = "會員可以改電話嗎" }));
        Assert.Equal(decisions[^1], Id(answer["citations"]![0]!, "knowledgeId"));
        Assert.Contains("第 3 次調整", answer["answer"]!.ToString());
    }

    [Fact]
    public async Task TaskNames_TrimAndDeduplicateWithinProposalAndExistingChildren()
    {
        var provider = new ControlledAi
        {
            Propose = (input, _) => Task.FromResult(new Proposal("摘要", new("決定", input.Item.Description),
                [new("  相同工作  ", ""), new("相同工作", ""), new("其他工作", "")], [], []))
        };
        using var app = new TestApp { Provider = provider };
        using var client = await app.Login();
        var item = await Create(client);
        using (var scope = app.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<BoardDb>();
            var stage = await db.Stages.SingleAsync(stage => stage.ProjectId == 1 &&
                stage.Kind == ItemKind.Task && stage.IsInitial);
            db.WorkItems.Add(new()
            {
                ProjectId = 1, Number = 100, Kind = ItemKind.Task, ParentId = Id(item),
                Title = " 相同工作 ", StageId = stage.Id, CreatedById = 1
            });
            await db.SaveChangesAsync();
        }
        item = await Move(client, item, Stage(await Board(client), "Story", 1));
        var detail = await Json(await client.GetAsync($"/api/projects/1/work-items/{Id(item)}"));
        var run = await Wait(client, Id(detail["runs"]![0]!));
        await Json(await client.PostAsJsonAsync($"/api/projects/1/runs/{Id(run)}/approve", Approval(item, run)));
        detail = await Json(await client.GetAsync($"/api/projects/1/work-items/{Id(item)}"));
        Assert.Equal(new[] { "相同工作", "其他工作" }, detail["children"]!.AsArray()
            .Select(child => child!["title"]!.ToString().Trim()));
    }

    [Fact]
    public async Task TaskFailure_RollsBackAutomaticReplacementAndItsLog()
    {
        using var app = new TestApp { LogLevel = "Information" };
        using var client = await app.Login();
        var (item, run) = await Propose(client, "會員電話", "會員可以自己改電話。");
        item = await Json(await client.PostAsJsonAsync($"/api/projects/1/runs/{Id(run)}/approve", Approval(item, run)));
        item = await Json(await client.PatchAsJsonAsync($"/api/projects/1/work-items/{Id(item)}", new
        {
            version = Id(item, "version"), title = "會員地址", description = "會員可以改地址。"
        }));
        run = await Wait(client, Id(await Json(await client.PostAsJsonAsync(
            $"/api/projects/1/work-items/{Id(item)}/runs", new { }))));
        var before = (await Json(await client.GetAsync("/api/projects/1/knowledge"))).ToJsonString();
        using var scope = app.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<BoardDb>();
        await db.Database.ExecuteSqlRawAsync("""
            CREATE TRIGGER reject_new_task BEFORE INSERT ON WorkItems WHEN NEW.Kind = 'Task'
            BEGIN SELECT RAISE(ABORT, 'test_failure'); END
            """);
        await Error(await client.PostAsJsonAsync($"/api/projects/1/runs/{Id(run)}/approve", Approval(item, run)),
            500, "internal_error");
        Assert.Equal(before, (await Json(await client.GetAsync("/api/projects/1/knowledge"))).ToJsonString());
        Assert.Equal("AwaitingApproval", (await Wait(client, Id(run)))["status"]!.ToString());
        Assert.DoesNotContain(app.Logs.Messages, message => message.Contains($"同意工作 {Id(run)}"));
    }

    [Fact]
    public async Task ExplicitKeep_PreservesPreviousDecision()
    {
        using var app = new TestApp();
        using var client = await app.Login();
        var (item, run) = await Propose(client, "會員電話", "會員只做電話修改。");
        item = await Json(await client.PostAsJsonAsync($"/api/projects/1/runs/{Id(run)}/approve",
            Approval(item, run)));
        item = await Json(await client.PatchAsJsonAsync($"/api/projects/1/work-items/{Id(item)}", new
        {
            version = Id(item, "version"), title = "會員電話", description = "會員電話與地址都可以修改。"
        }));
        run = await Wait(client, Id(await Json(await client.PostAsJsonAsync(
            $"/api/projects/1/work-items/{Id(item)}/runs", new { }))));
        Assert.NotEmpty(run["proposal"]!["conflicts"]!.AsArray());
        await Json(await client.PostAsJsonAsync($"/api/projects/1/runs/{Id(run)}/approve", Approval(item, run)));
        var knowledge = (await Json(await client.GetAsync("/api/projects/1/knowledge"))).AsArray();
        Assert.Equal(2, knowledge.Count(entry => entry!["sourceWorkItemId"]?.GetValue<int>() == Id(item) &&
            entry["supersededById"] is null));
    }
}

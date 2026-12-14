using System.Data.Common;
using Microsoft.EntityFrameworkCore.Diagnostics;
using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using DecisionBoard.Api.Domain;
using DecisionBoard.Api.Infrastructure;
using Microsoft.EntityFrameworkCore;
using System.Collections.Concurrent;
using static DecisionBoard.Tests.TestSupport;

namespace DecisionBoard.Tests;

public class WorkflowRuleTests : IClassFixture<TestApp>
{
    private readonly TestApp app;

    public WorkflowRuleTests(TestApp app) => this.app = app;

    private async Task WithDb(Func<BoardDb, Task> action)
    {
        using var scope = app.Services.CreateScope();
        await action(scope.ServiceProvider.GetRequiredService<BoardDb>());
    }

    [Fact]
    public async Task InvalidTransitionAndVersion_NoChange()
    {
        using var client = await app.Login();
        var item = await Create(client);
        var before = item.ToJsonString();
        await Error(await client.PostAsJsonAsync($"/api/projects/1/work-items/{Id(item)}/move", new { toStageId = Stage(await Board(client), "Story", 4), version = 1 }), 409, "transition_not_allowed");
        await Error(await client.PatchAsJsonAsync($"/api/projects/1/work-items/{Id(item)}", new { title = "修改", description = "", version = 99 }), 409, "version_conflict");
        var detail = await Json(await client.GetAsync($"/api/projects/1/work-items/{Id(item)}"));
        Assert.Equal(item["title"]!.ToString(), detail["title"]!.ToString());
        Assert.Equal(1, Id(detail, "version"));
        Assert.Equal(Id(item, "stageId"), Id(detail, "stageId"));
    }

    [Fact]
    public async Task UnapprovedAndDuplicateRun_RejectWithoutChange()
    {
        using var client = await app.Login();
        var (item, run) = await Propose(client);
        await Error(await client.PostAsJsonAsync($"/api/projects/1/work-items/{Id(item)}/move", new { toStageId = Stage(await Board(client), "Story", 2), version = Id(item, "version"), note = DefaultNote }), 409, "approval_required");
        await Error(await client.PostAsJsonAsync($"/api/projects/1/work-items/{Id(item)}/runs", new { }), 409, "run_not_retryable");
        var detail = await Json(await client.GetAsync($"/api/projects/1/work-items/{Id(item)}"));
        Assert.Single(detail["runs"]!.AsArray());
        Assert.Equal(Id(item, "stageId"), Id(detail, "stageId"));
        Assert.Equal(Id(item, "version"), Id(detail, "version"));
        Assert.Equal("AwaitingApproval", (await Wait(client, Id(run)))["status"]!.ToString());
    }

    [Fact]
    public async Task EditedContent_ProposalStale()
    {
        using var client = await app.Login();
        var (item, run) = await Propose(client);
        await Json(await client.PatchAsJsonAsync($"/api/projects/1/work-items/{Id(item)}", new { title = "修改後", description = "內容改了", version = Id(item, "version") }));
        await Error(await client.PostAsJsonAsync($"/api/projects/1/runs/{Id(run)}/approve", Approval(item, run)), 409, "stale_proposal");
        Assert.Equal("Stale", (await Wait(client, Id(run), "Stale"))["status"]!.ToString());
    }

    [Fact]
    public async Task OpenChildren_CannotFinishStory()
    {
        // 檢查階段改由替身通過，才能讓故事走到最後一個非終點階段。
        using var app = new TestApp { Provider = PassingReviewer() };
        using var client = await app.Login();
        var (item, run) = await Propose(client);
        item = await Json(await client.PostAsJsonAsync($"/api/projects/1/runs/{Id(run)}/approve", Approval(item, run)));
        var board = await Board(client);
        item = (await SubmitForReview(client, item, Stage(board, "Story", 2))).Item;
        Assert.Equal(Stage(board, "Story", 3), Id(item, "stageId"));
        await Error(await client.PostAsJsonAsync($"/api/projects/1/work-items/{Id(item)}/move", new { toStageId = Stage(board, "Story", 4), version = Id(item, "version") }), 409, "children_not_done");
        var detail = await Json(await client.GetAsync($"/api/projects/1/work-items/{Id(item)}"));
        Assert.Equal(Id(item, "stageId"), Id(detail, "stageId"));
    }

    [Fact]
    public async Task EditThenRetry_NewContentCanRun()
    {
        using var client = await app.Login();
        var (item, run) = await Propose(client);
        item = await Json(await client.PatchAsJsonAsync($"/api/projects/1/work-items/{Id(item)}", new { version = Id(item, "version"), title = "新付款需求", description = "付款支援轉帳" }));
        var retry = await Json(await client.PostAsJsonAsync($"/api/projects/1/work-items/{Id(item)}/runs", new { }));
        retry = await Wait(client, Id(retry));
        Assert.Equal(Id(item, "contentVersion"), Id(retry, "contentVersion"));
        Assert.Equal("新付款需求", retry["proposal"]!["decision"]!["title"]!.ToString());
        Assert.Equal("Stale", (await Wait(client, Id(run), "Stale"))["status"]!.ToString());
    }

    [Fact]
    public async Task TrackedVersion_SecondWriterRejected()
    {
        using var client = await app.Login();
        var item = await Create(client);
        using var firstScope = app.Services.CreateScope();
        using var secondScope = app.Services.CreateScope();
        var first = firstScope.ServiceProvider.GetRequiredService<BoardDb>();
        var second = secondScope.ServiceProvider.GetRequiredService<BoardDb>();
        var a = await first.WorkItems.SingleAsync(w => w.Id == Id(item));
        var b = await second.WorkItems.SingleAsync(w => w.Id == Id(item));
        a.Title = "第一個寫入"; a.Version++;
        b.Title = "第二個寫入"; b.Version++;
        await first.SaveChangesAsync();
        await Assert.ThrowsAsync<DbUpdateConcurrencyException>(() => second.SaveChangesAsync());
        Assert.Equal("第一個寫入", (await Json(await client.GetAsync($"/api/projects/1/work-items/{Id(item)}")))["title"]!.ToString());
    }

    [Fact]
    public async Task MoveInsertRunFailure_NoCardChanges()
    {
        using var client = await app.Login();
        var item = await Create(client);
        await WithDb(db => db.Database.ExecuteSqlRawAsync("CREATE TRIGGER reject_runs BEFORE INSERT ON AiRuns BEGIN SELECT RAISE(ABORT, 'test_failure'); END"));
        try
        {
            await Error(await client.PostAsJsonAsync($"/api/projects/1/work-items/{Id(item)}/move", new { version = Id(item, "version"), toStageId = Stage(await Board(client), "Story", 1) }), 500, "internal_error");
            var detail = await Json(await client.GetAsync($"/api/projects/1/work-items/{Id(item)}"));
            Assert.Equal(Id(item, "version"), Id(detail, "version"));
            Assert.Equal(Id(item, "stageId"), Id(detail, "stageId"));
            Assert.Empty(detail["runs"]!.AsArray());
        }
        finally { await WithDb(db => db.Database.ExecuteSqlRawAsync("DROP TRIGGER reject_runs")); }
    }

    [Fact]
    public async Task MoveFailure_StaleUpdateRollsBack()
    {
        using var client = await app.Login();
        var (item, run) = await Propose(client);
        await WithDb(db => db.Database.ExecuteSqlRawAsync("CREATE TRIGGER reject_move BEFORE UPDATE ON WorkItems WHEN NEW.StageId <> OLD.StageId BEGIN SELECT RAISE(ABORT, 'test_failure'); END"));
        try
        {
            await Error(await client.PostAsJsonAsync($"/api/projects/1/work-items/{Id(item)}/move", new { version = Id(item, "version"), toStageId = Stage(await Board(client), "Story", 0) }), 500, "internal_error");
            Assert.Equal("AwaitingApproval", (await Wait(client, Id(run)))["status"]!.ToString());
            var detail = await Json(await client.GetAsync($"/api/projects/1/work-items/{Id(item)}"));
            Assert.Equal(Id(item, "version"), Id(detail, "version"));
            Assert.Equal(Id(item, "stageId"), Id(detail, "stageId"));
        }
        finally { await WithDb(db => db.Database.ExecuteSqlRawAsync("DROP TRIGGER reject_move")); }
    }

    [Fact]
    public async Task ActiveRunUniqueIndex_RejectsDuplicate()
    {
        using var client = await app.Login();
        var (item, _) = await Propose(client);
        await WithDb(async db =>
        {
            db.AiRuns.Add(new() { ProjectId = 1, WorkItemId = Id(item), StageId = Id(item, "stageId"), AgentId = 1 });
            await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());
        });
    }

    [Fact]
    public async Task ReenterAgentStage_FourthRunRefused()
    {
        using var client = await app.Login();
        var board = await Board(client);
        var item = await Create(client);
        for (var i = 0; i < 3; i++)
        {
            item = await Move(client, item, Stage(board, "Story", 1));
            var detail = await Json(await client.GetAsync($"/api/projects/1/work-items/{Id(item)}"));
            await Wait(client, Id(detail["runs"]![0]!));
            item = await Move(client, item, Stage(board, "Story", 0));
        }
        await Error(await client.PostAsJsonAsync($"/api/projects/1/work-items/{Id(item)}/move", new { version = Id(item, "version"), toStageId = Stage(board, "Story", 1) }), 409, "run_limit_reached");
        var after = await Json(await client.GetAsync($"/api/projects/1/work-items/{Id(item)}"));
        Assert.Equal(3, after["runs"]!.AsArray().Count);
        Assert.Equal(Id(item, "stageId"), Id(after, "stageId"));
        Assert.Equal(Id(item, "version"), Id(after, "version"));
    }

    [Fact]
    public async Task BackwardAndCompletedStory_RespectTransitions()
    {
        using var app = new TestApp { Provider = PassingReviewer() };
        using var client = await app.Login();
        var board = await Board(client);
        var (item, run) = await Propose(client);
        item = await Move(client, item, Stage(board, "Story", 0));
        Assert.Equal("Stale", (await Wait(client, Id(run), "Stale"))["status"]!.ToString());
        item = await Move(client, item, Stage(board, "Story", 1));
        var detail = await Json(await client.GetAsync($"/api/projects/1/work-items/{Id(item)}"));
        run = await Wait(client, Id(detail["runs"]![0]!));
        item = await Json(await client.PostAsJsonAsync($"/api/projects/1/runs/{Id(run)}/approve", Approval(item, run)));
        detail = await Json(await client.GetAsync($"/api/projects/1/work-items/{Id(item)}"));
        var task = detail["children"]![0]!;
        Assert.Equal(Id(item), Id(task, "parentId"));
        Assert.Equal(Stage(board, "Task", 0), Id(task, "stageId"));
        task = await Move(client, task, Stage(board, "Task", 1));
        task = await Move(client, task, Stage(board, "Task", 0));
        task = await Move(client, task, Stage(board, "Task", 1));
        task = (await SubmitForReview(client, task, Stage(board, "Task", 2))).Item;
        Assert.Equal(Stage(board, "Task", 3), Id(task, "stageId"));
        await Move(client, task, Stage(board, "Task", 4));
        item = (await SubmitForReview(client, item, Stage(board, "Story", 2))).Item;
        Assert.Equal(Stage(board, "Story", 3), Id(item, "stageId"));
        item = await Move(client, item, Stage(board, "Story", 4));
        var response = await client.PostAsJsonAsync($"/api/projects/1/work-items/{Id(item)}/move", new { version = Id(item, "version"), toStageId = Stage(board, "Story", 3) });
        await Error(response, 409, "transition_not_allowed");
        Assert.Empty(System.Text.Json.Nodes.JsonNode.Parse(await response.Content.ReadAsStringAsync())!["allowedStages"]!.AsArray());
    }

    [Fact]
    public async Task A2_ApprovedReentryDoesNotConsumeRunsAndCanAdvance()
    {
        using var app = new TestApp { Provider = PassingReviewer() };
        using var client = await app.Login();
        var board = await Board(client);
        var (item, run) = await Propose(client);
        item = await Json(await client.PostAsJsonAsync($"/api/projects/1/runs/{Id(run)}/approve", Approval(item, run)));
        for (var attempt = 0; attempt < 4; attempt++)
        {
            item = await Move(client, item, Stage(board, "Story", 0));
            item = await Move(client, item, Stage(board, "Story", 1));
        }
        var detail = await Json(await client.GetAsync($"/api/projects/1/work-items/{Id(item)}"));
        Assert.Single(detail["runs"]!.AsArray());
        // 反覆進出同意過的階段不會多排工作；之後帶說明送檢查，通過就自動前進。
        var (advanced, _) = await SubmitForReview(client, item, Stage(board, "Story", 2));
        Assert.Equal(Stage(board, "Story", 3), Id(advanced, "stageId"));
    }
}

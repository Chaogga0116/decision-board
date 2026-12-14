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

public class ApprovalTests : IClassFixture<TestApp>
{
    private readonly TestApp app;

    public ApprovalTests(TestApp app) => this.app = app;

    private async Task WithDb(Func<BoardDb, Task> action)
    {
        using var scope = app.Services.CreateScope();
        await action(scope.ServiceProvider.GetRequiredService<BoardDb>());
    }

    [Fact]
    public async Task MissingOrUnknownConflict_RollsBack()
    {
        using var client = await app.Login();
        var (item, run) = await Propose(client, "付款銀行轉帳", "付款僅支援銀行轉帳，暫不接信用卡。");
        Assert.NotEmpty(run["proposal"]!["conflicts"]!.AsArray());
        foreach (var resolutions in new[] { Array.Empty<object>(), new object[] { new { knowledgeId = 99999, action = "supersede" } } })
            await Error(await client.PostAsJsonAsync($"/api/projects/1/runs/{Id(run)}/approve", new { version = Id(item, "version"), resolutions }), 422, "conflict_unresolved");
        Assert.Equal("AwaitingApproval", (await Wait(client, Id(run)))["status"]!.ToString());
        var detail = await Json(await client.GetAsync($"/api/projects/1/work-items/{Id(item)}"));
        Assert.Empty(detail["children"]!.AsArray());
        Assert.Equal(Id(item, "version"), Id(detail, "version"));
    }

    [Fact]
    public async Task ConcurrentApproval_ExactlyOnce()
    {
        using var client = await app.Login();
        var (item, run) = await Propose(client);
        var responses = await Task.WhenAll(Enumerable.Range(0, 2).Select(_ => client.PostAsJsonAsync($"/api/projects/1/runs/{Id(run)}/approve", Approval(item, run))));
        Assert.Single(responses, r => r.IsSuccessStatusCode);
        await Error(responses.Single(r => !r.IsSuccessStatusCode), 409, "already_decided");
        var detail = await Json(await client.GetAsync($"/api/projects/1/work-items/{Id(item)}"));
        Assert.Single(detail["children"]!.AsArray());
        var knowledge = await Json(await client.GetAsync("/api/projects/1/knowledge"));
        Assert.Single(knowledge.AsArray(), k => k!["sourceWorkItemId"]?.GetValue<int>() == Id(item));
    }

    [Fact]
    public async Task RejectedRuns_FourthRunRefused()
    {
        using var client = await app.Login();
        var (item, run) = await Propose(client);
        for (var attempt = 1; attempt <= 3; attempt++)
        {
            item = await Json(await client.PostAsJsonAsync($"/api/projects/1/runs/{Id(run)}/reject", new { version = Id(item, "version"), note = "請調整" }));
            var response = await client.PostAsJsonAsync($"/api/projects/1/work-items/{Id(item)}/runs", new { });
            if (attempt == 3) await Error(response, 409, "run_limit_reached");
            else run = await Wait(client, Id(await Json(response)));
        }
        var detail = await Json(await client.GetAsync($"/api/projects/1/work-items/{Id(item)}"));
        Assert.Equal(3, detail["runs"]!.AsArray().Count);
    }

    [Fact]
    public async Task ApprovalClaimIgnored_NoWrites()
    {
        using var client = await app.Login();
        var (item, run) = await Propose(client);
        var before = (await Json(await client.GetAsync("/api/projects/1/knowledge"))).ToJsonString();
        await WithDb(db => db.Database.ExecuteSqlRawAsync("CREATE TRIGGER ignore_approval BEFORE UPDATE ON AiRuns WHEN NEW.Status = 'Approved' BEGIN SELECT RAISE(IGNORE); END"));
        try
        {
            await Error(await client.PostAsJsonAsync($"/api/projects/1/runs/{Id(run)}/approve", Approval(item, run)), 409, "already_decided");
            Assert.Equal(before, (await Json(await client.GetAsync("/api/projects/1/knowledge"))).ToJsonString());
            Assert.Equal("AwaitingApproval", (await Wait(client, Id(run)))["status"]!.ToString());
            var detail = await Json(await client.GetAsync($"/api/projects/1/work-items/{Id(item)}"));
            Assert.Empty(detail["children"]!.AsArray());
            Assert.Equal(Id(item, "version"), Id(detail, "version"));
        }
        finally { await WithDb(db => db.Database.ExecuteSqlRawAsync("DROP TRIGGER ignore_approval")); }
    }

    [Fact]
    public async Task TaskInsertFailure_EntireApprovalRollsBack()
    {
        using var client = await app.Login();
        var (item, run) = await Propose(client, "付款改變銀行轉帳", "付款僅支援銀行轉帳，暫不接信用卡。");
        var before = (await Json(await client.GetAsync("/api/projects/1/knowledge"))).ToJsonString();
        await WithDb(db => db.Database.ExecuteSqlRawAsync("CREATE TRIGGER reject_tasks BEFORE INSERT ON WorkItems WHEN NEW.Kind = 'Task' BEGIN SELECT RAISE(ABORT, 'test_failure'); END"));
        try
        {
            await Error(await client.PostAsJsonAsync($"/api/projects/1/runs/{Id(run)}/approve", new
            {
                version = Id(item, "version"),
                resolutions = run["proposal"]!["conflicts"]!.AsArray().Select(c => new { knowledgeId = Id(c!, "knowledgeId"), action = "supersede" })
            }), 500, "internal_error");
            Assert.Equal("AwaitingApproval", (await Wait(client, Id(run)))["status"]!.ToString());
            Assert.Equal(before, (await Json(await client.GetAsync("/api/projects/1/knowledge"))).ToJsonString());
            var detail = await Json(await client.GetAsync($"/api/projects/1/work-items/{Id(item)}"));
            Assert.Empty(detail["children"]!.AsArray());
            Assert.Equal(Id(item, "version"), Id(detail, "version"));
        }
        finally { await WithDb(db => db.Database.ExecuteSqlRawAsync("DROP TRIGGER reject_tasks")); }
    }

    [Fact]
    public async Task ConflictAlreadySuperseded_MarkedStaleNoWritesAndCanRetry()
    {
        using var client = await app.Login();
        var (item, run) = await Propose(client, "付款銀行轉帳變更", "付款僅支援銀行轉帳，暫不接信用卡。");
        Assert.Contains(run["proposal"]!["conflicts"]!.AsArray(), c => Id(c!, "knowledgeId") == 2);
        await WithDb(db => db.KnowledgeEntries.Where(k => k.Id == 2).ExecuteUpdateAsync(s => s.SetProperty(k => k.SupersededById, 3)));
        try
        {
            var before = (await Json(await client.GetAsync("/api/projects/1/knowledge"))).ToJsonString();
            await Error(await client.PostAsJsonAsync($"/api/projects/1/runs/{Id(run)}/approve", new
            {
                version = Id(item, "version"),
                resolutions = run["proposal"]!["conflicts"]!.AsArray().Select(c => new { knowledgeId = Id(c!, "knowledgeId"), action = "supersede" })
            }), 409, "stale_proposal");
            Assert.Equal(before, (await Json(await client.GetAsync("/api/projects/1/knowledge"))).ToJsonString());
            var stale = await Json(await client.GetAsync($"/api/projects/1/runs/{Id(run)}"));
            Assert.Equal("Stale", stale["status"]!.ToString());
            Assert.Null(stale["decidedById"]);
            Assert.Null(stale["decidedAt"]);
            var retried = await Json(await client.PostAsync($"/api/projects/1/work-items/{Id(item)}/runs", null));
            Assert.NotEqual(Id(run), Id(retried));
        }
        finally { await WithDb(db => db.KnowledgeEntries.Where(k => k.Id == 2).ExecuteUpdateAsync(s => s.SetProperty(k => k.SupersededById, (int?)null))); }
    }

    [Fact]
    public async Task WrongVersion_ApproveAndRejectRollback()
    {
        using var client = await app.Login();
        var (item, run) = await Propose(client);
        await Error(await client.PostAsJsonAsync($"/api/projects/1/runs/{Id(run)}/approve", new { version = 9999, resolutions = Array.Empty<object>() }), 409, "version_conflict");
        await Error(await client.PostAsJsonAsync($"/api/projects/1/runs/{Id(run)}/reject", new { version = 9999, note = "退回" }), 409, "version_conflict");
        Assert.Equal("AwaitingApproval", (await Wait(client, Id(run)))["status"]!.ToString());
        var detail = await Json(await client.GetAsync($"/api/projects/1/work-items/{Id(item)}"));
        Assert.Empty(detail["children"]!.AsArray());
        Assert.Equal(Id(item, "version"), Id(detail, "version"));
    }

    [Fact]
    public async Task NullConflictResolution_ValidationAndNoChange()
    {
        using var client = await app.Login();
        var (item, run) = await Propose(client, "付款銀行轉帳", "付款僅支援銀行轉帳，暫不接信用卡。");
        await Error(await client.PostAsJsonAsync($"/api/projects/1/runs/{Id(run)}/approve", new { version = Id(item, "version"), resolutions = new object?[] { null } }), 422, "conflict_unresolved");
        Assert.Equal("AwaitingApproval", (await Wait(client, Id(run)))["status"]!.ToString());
    }

    [Fact]
    public async Task ConflictActions_RejectUnknownDuplicateAndInvalidAction()
    {
        using var client = await app.Login();
        var (item, run) = await Propose(client, "付款銀行轉帳", "付款僅支援銀行轉帳，暫不接信用卡。");
        foreach (var resolutions in new[] {
            new[] { new { knowledgeId = 2, action = "delete" } },
            new[] { new { knowledgeId = 2, action = "keep" }, new { knowledgeId = 2, action = "keep" } },
            new[] { new { knowledgeId = 2, action = "keep" }, new { knowledgeId = 9999, action = "keep" } } })
        {
            var response = await client.PostAsJsonAsync($"/api/projects/1/runs/{Id(run)}/approve", new { version = Id(item, "version"), resolutions });
            await Error(response, 422, "conflict_unresolved");
            Assert.NotNull(System.Text.Json.Nodes.JsonNode.Parse(await response.Content.ReadAsStringAsync())!["missing"]);
        }
        Assert.Equal("AwaitingApproval", (await Wait(client, Id(run)))["status"]!.ToString());
    }

    [Fact]
    public async Task ApproveAfterAgentPermissionRevoked_NoTasks()
    {
        using var client = await app.Login();
        var (item, run) = await Propose(client);
        Assert.NotEmpty(run["proposal"]!["tasks"]!.AsArray());
        using var scope = app.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<BoardDb>();
        await db.Agents.Where(a => a.ProjectId == 1).ExecuteUpdateAsync(s => s.SetProperty(a => a.AllowCreateTasks, false));
        try
        {
            await Json(await client.PostAsJsonAsync($"/api/projects/1/runs/{Id(run)}/approve", Approval(item, run)));
            Assert.Empty((await Json(await client.GetAsync($"/api/projects/1/work-items/{Id(item)}")))["children"]!.AsArray());
        }
        finally { await db.Agents.Where(a => a.ProjectId == 1).ExecuteUpdateAsync(s => s.SetProperty(a => a.AllowCreateTasks, true)); }
    }
}

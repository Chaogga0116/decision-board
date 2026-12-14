using System.Data.Common;
using System.Net.Http.Json;
using DecisionBoard.Api.Domain;
using DecisionBoard.Api.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using static DecisionBoard.Tests.TestSupport;

namespace DecisionBoard.Tests;

public class LoggingTests
{
    [Fact]
    public async Task A5_ApprovalAndRejectionAreLogged()
    {
        using var app = new TestApp { LogLevel = "Information" };
        using var client = await app.Login();
        var (item, run) = await Propose(client);
        await Json(await client.PostAsJsonAsync($"/api/projects/1/runs/{Id(run)}/approve", new
        {
            version = Id(item, "version"),
            resolutions = run["proposal"]!["conflicts"]!.AsArray().Select(conflict => new
            {
                knowledgeId = Id(conflict!, "knowledgeId"), action = "supersede"
            })
        }));
        Assert.Contains(app.Logs.Messages, message => message.Contains($"同意工作 {Id(run)}") &&
            message.Contains("決定人 1") && message.Contains("取代決定 1"));
        (item, run) = await Propose(client);
        await Json(await client.PostAsJsonAsync($"/api/projects/1/runs/{Id(run)}/reject", new { version = Id(item, "version"), note = "調整" }));
        Assert.Contains(app.Logs.Messages, message => message.Contains($"退回工作 {Id(run)}") && message.Contains("決定人 1"));
    }

    [Fact]
    public async Task A5_AiFailureLogsOnlySafeIdentifiers()
    {
        var ai = new ControlledAi { Propose = (_, _) => throw new InvalidOperationException("secret_customer_key") };
        using var app = new TestApp { Provider = ai, LogLevel = "Information" };
        using var client = await app.Login();
        var item = await Move(client, await Create(client), Stage(await Board(client), "Story", 1));
        var detail = await Json(await client.GetAsync($"/api/projects/1/work-items/{Id(item)}"));
        var runId = Id(detail["runs"]![0]!);
        await Wait(client, runId, "Failed");
        Assert.Contains(app.Logs.Messages, message => message.Contains($"工作 {runId}") && message.Contains("ai_failed") && message.Contains("InvalidOperationException"));
        Assert.DoesNotContain(app.Logs.Messages, message => message.Contains("secret_customer_key"));
        Assert.DoesNotContain(app.Logs.Entries, entry => entry.Exception?.ToString().Contains("secret_customer_key") == true);
    }

    [Fact]
    public async Task A5_UnexpectedApiExceptionLogsPathAndExceptionWithoutRequestBody()
    {
        using var app = new TestApp();
        using var client = await app.Login();
        using var scope = app.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<BoardDb>();
        await db.Database.ExecuteSqlRawAsync(
            "CREATE TRIGGER fail_create BEFORE INSERT ON WorkItems BEGIN SELECT RAISE(ABORT, 'database_failure'); END");
        await Error(await client.PostAsJsonAsync("/api/projects/1/work-items",
            new { kind = "Story", title = "private_request_body", description = "private_request_body" }), 500, "internal_error");
        var entry = Assert.Single(app.Logs.Entries, entry => entry.Category.EndsWith("ApiExceptionHandler"));
        Assert.Contains("/api/projects/1/work-items", entry.Message);
        Assert.IsType<DbUpdateException>(entry.Exception);
        Assert.DoesNotContain("private_request_body", entry.Message);
    }
}

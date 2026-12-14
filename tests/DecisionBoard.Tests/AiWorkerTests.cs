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

public class AiWorkerTests
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task RunningProposalChanged_LateResultDiscarded(bool edit)
    {
        var ai = new ControlledAi { Block = true };
        using var app = new TestApp { Provider = ai };
        using var client = await app.Login();
        var board = await Board(client);
        var item = await Move(client, await Create(client), Stage(board, "Story", 1));
        await ai.Started.Task.WaitAsync(TimeSpan.FromSeconds(10));
        var detail = await Json(await client.GetAsync($"/api/projects/1/work-items/{Id(item)}"));
        var runId = Id(detail["runs"]![0]!);
        Assert.Equal("Running", detail["runs"]![0]!["status"]!.ToString());
        if (edit) await Json(await client.PatchAsJsonAsync($"/api/projects/1/work-items/{Id(item)}", new { version = Id(item, "version"), title = "內容變更", description = "變更後" }));
        else await Move(client, item, Stage(board, "Story", 0));
        ai.Release.TrySetResult();
        await Wait(client, runId, "Stale");
        // 第二件工作結束表示單一讀取者已經處理完第一件的晚到結果。
        await Propose(client, "付款銀行轉帳", "付款支援銀行轉帳");
        var stale = await Wait(client, runId, "Stale");
        Assert.Null(stale["proposal"]);
        await Error(await client.PostAsJsonAsync($"/api/projects/1/runs/{runId}/approve", new { version = Id(item, "version"), resolutions = Array.Empty<object>() }), 409, "stale_proposal");
    }

    [Fact]
    public async Task Restart_RunningRunRecovered()
    {
        var ai = new ControlledAi { Block = true };
        var first = new TestApp { Provider = ai, DeleteDatabase = false };
        var path = first.DatabasePath;
        int runId;
        using (var client = await first.Login())
        {
            var item = await Move(client, await Create(client), Stage(await Board(client), "Story", 1));
            await ai.Started.Task.WaitAsync(TimeSpan.FromSeconds(10));
            var detail = await Json(await client.GetAsync($"/api/projects/1/work-items/{Id(item)}"));
            runId = Id(detail["runs"]![0]!);
            Assert.Equal("Running", detail["runs"]![0]!["status"]!.ToString());
        }
        first.Dispose();
        using var second = new TestApp { DatabasePath = path };
        using var newClient = second.CreateClient(new() { AllowAutoRedirect = false });
        await Json(await newClient.PostAsJsonAsync("/api/auth/login", new { userName = "an", password = first.Password }));
        await Wait(newClient, runId);
    }

    [Theory]
    [InlineData("Running")]
    [InlineData("AwaitingApproval")]
    public async Task A6_DatabaseFailureOnOneJobDoesNotStopNextJob(string failureStatus)
    {
        var interceptor = new ThrowOnceOnRunStatus(failureStatus);
        using var app = new TestApp
        {
            ConfigureServices = services =>
            services.AddDbContext<BoardDb>(options => options.AddInterceptors(interceptor))
        };
        using var client = await app.Login();
        var first = await Move(client, await Create(client), Stage(await Board(client), "Story", 1));
        await interceptor.Thrown.Task.WaitAsync(TimeSpan.FromSeconds(5));
        var second = await Propose(client, "付款銀行轉帳", "付款支援銀行轉帳");
        Assert.Equal("AwaitingApproval", second.Run["status"]!.ToString());
        var detail = await Json(await client.GetAsync($"/api/projects/1/work-items/{Id(first)}"));
        Assert.Equal("Failed", detail["runs"]![0]!["status"]!.ToString());
        Assert.Equal("ai_failed", detail["runs"]![0]!["errorCode"]!.ToString());
        Assert.Equal(1, interceptor.Failures);
    }
}

public class ThrowOnceOnRunStatus(string failureStatus) : DbCommandInterceptor
{
    public TaskCompletionSource Thrown { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
    public int Failures;

    public override ValueTask<InterceptionResult<int>> NonQueryExecutingAsync(
        DbCommand command, CommandEventData eventData, InterceptionResult<int> result,
        CancellationToken cancellationToken = default)
    {
        if (command.CommandText.Contains("UPDATE \"AiRuns\"") &&
            command.Parameters.Cast<DbParameter>().Any(parameter => parameter.Value?.ToString() == failureStatus) &&
            Interlocked.CompareExchange(ref Failures, 1, 0) == 0)
        {
            Thrown.TrySetResult();
            throw new InvalidOperationException("替身資料庫故障");
        }
        return base.NonQueryExecutingAsync(command, eventData, result, cancellationToken);
    }
}

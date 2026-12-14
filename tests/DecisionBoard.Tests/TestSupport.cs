using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Controllers;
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

public class TestApp : WebApplicationFactory<Program>
{
    public string Password = Convert.ToHexString(RandomNumberGenerator.GetBytes(16));
    public string DatabasePath = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, Guid.NewGuid() + ".db"));
    public int LoginLimit = 1000;
    public int AskLimit = 1000;
    public bool DeleteDatabase = true;
    public bool ConfigurePassword = true;
    public string LogLevel = "Warning";
    public IAiProvider? Provider;
    public Action<IServiceCollection>? ConfigureServices;
    public Dictionary<string, string?> Settings = new();
    public readonly LogCapture Logs = new();
    private readonly StatusContract contract = new();
    protected override void ConfigureWebHost(IWebHostBuilder builder) => builder.ConfigureLogging(log => log.ClearProviders().AddProvider(Logs)).ConfigureServices(services =>
    {
        ConfigureServices?.Invoke(services);
        if (Provider is not null) { services.RemoveAll<IAiProvider>(); services.AddSingleton(Provider); }
        services.AddSingleton<IStartupFilter>(contract);
    }).ConfigureAppConfiguration((_, config) =>
        config.AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Database:Path"] = DatabasePath,
            ["Demo:Password"] = ConfigurePassword ? Password : null,
            ["RateLimits:Login"] = LoginLimit.ToString(),
            ["RateLimits:Ask"] = AskLimit.ToString(),
            ["Logging:LogLevel:Default"] = LogLevel
        }.Concat(Settings)));
    public async Task<HttpClient> Login(string name = "an")
    {
        var client = CreateClient(new() { AllowAutoRedirect = false });
        var response = await client.PostAsJsonAsync("/api/auth/login", new { userName = name, password = Password });
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return client;
    }
    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);
        if (disposing && DeleteDatabase) foreach (var path in new[] { DatabasePath, DatabasePath + "-wal", DatabasePath + "-shm" }) File.Delete(path);
        if (disposing) Assert.Empty(contract.Undeclared);
    }
}

// 所有測試共用的檢查：實際回過的狀態碼都必須宣告在該支 API 上，Swagger 才不會漏列錯誤。
public class StatusContract : IStartupFilter
{
    public ConcurrentBag<string> Undeclared { get; } = [];
    public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next) => app =>
    {
        app.Use(async (context, run) =>
        {
            await run(context);
            var endpoint = context.Features.Get<IExceptionHandlerFeature>()?.Endpoint ?? context.GetEndpoint();
            if (endpoint?.Metadata.GetMetadata<ControllerActionDescriptor>() is null) return;
            var declared = endpoint.Metadata.GetOrderedMetadata<ProducesResponseTypeAttribute>().Select(type => type.StatusCode);
            if (!declared.Contains(context.Response.StatusCode))
                Undeclared.Add($"{context.Request.Method} {context.Request.Path} {context.Response.StatusCode}");
        });
        next(app);
    };
}

public class LogCapture : ILoggerProvider
{
    public ConcurrentQueue<string> Messages { get; } = new();
    public ConcurrentQueue<(string Category, string Message, Exception? Exception)> Entries { get; } = new();
    public ILogger CreateLogger(string categoryName) => new CaptureLogger(categoryName, Messages, Entries);
    public void Dispose() { }
    private class CaptureLogger(string category, ConcurrentQueue<string> messages,
        ConcurrentQueue<(string Category, string Message, Exception? Exception)> entries) : ILogger
    {
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => true;
        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            var message = formatter(state, exception);
            messages.Enqueue(message);
            entries.Enqueue((category, message, exception));
        }
    }
}

public static class TestSupport
{
    public static async Task<JsonNode> Json(HttpResponseMessage response)
    {
        var body = await response.Content.ReadAsStringAsync();
        Assert.True(response.IsSuccessStatusCode, $"{response.StatusCode}: {body}");
        return JsonNode.Parse(body)!;
    }
    public static int Id(JsonNode node, string key = "id") => node[key]!.GetValue<int>();
    internal static async Task Error(HttpResponseMessage response, int status, string code)
    {
        Assert.Equal(status, (int)response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType!.MediaType);
        Assert.Equal(code, JsonNode.Parse(await response.Content.ReadAsStringAsync())!["code"]!.GetValue<string>());
        if (status == 500) Assert.Equal("系統暫時無法處理請求", JsonNode.Parse(await response.Content.ReadAsStringAsync())!["title"]!.ToString());
        Assert.Null(response.Headers.Location);
    }
    public static async Task<JsonNode> Board(HttpClient client) => await Json(await client.GetAsync("/api/projects/1/board"));
    public static int Stage(JsonNode board, string kind, int order) => Id(board["stages"]!.AsArray().Single(s =>
        s!["kind"]!.GetValue<string>() == kind && Id(s, "order") == order)!);
    public static async Task<JsonNode> Create(HttpClient client, string title = "報表匯出", string description = "報表只做手動匯出。") =>
        await Json(await client.PostAsJsonAsync("/api/projects/1/work-items", new { kind = "Story", title, description }));
    public static async Task<JsonNode> Move(HttpClient client, JsonNode item, int stage, string? note = null) => await Json(await client.PostAsJsonAsync(
        $"/api/projects/1/work-items/{Id(item)}/move", MoveBody(item, stage, note)));
    // 沒給的欄位整個不送，才能分辨「沒給」與「給了空值或 0」。
    public static JsonObject MoveBody(JsonNode item, int stage, string? note = null, int? assigneeId = null, bool? splitTasks = null)
    {
        var body = new JsonObject { ["toStageId"] = stage, ["version"] = Id(item, "version") };
        if (note is not null) body["note"] = note;
        if (assigneeId is not null) body["assigneeId"] = assigneeId;
        if (splitTasks is not null) body["splitTasks"] = splitTasks;
        return body;
    }
    public const string DefaultNote = "已依需求完成並自行測試過";
    public static JsonNode Card(JsonNode board, int number) => board["workItems"]!.AsArray().Single(card => Id(card!, "number") == number)!;
    public static async Task<JsonNode> Detail(HttpClient client, JsonNode item) =>
        await Json(await client.GetAsync($"/api/projects/1/work-items/{Id(item)}"));
    // 工作離開排隊與執行中才算做完（通過、不符或失敗），最多等十秒。
    public static async Task<JsonNode> Settled(HttpClient client, int runId)
    {
        var deadline = DateTime.UtcNow.AddSeconds(10);
        JsonNode run;
        do
        {
            run = await Json(await client.GetAsync($"/api/projects/1/runs/{runId}"));
            if (run["status"]!.GetValue<string>() is not ("Queued" or "Running")) return run;
            await Task.Delay(25);
        } while (DateTime.UtcNow < deadline);
        Assert.Fail($"工作沒有結束：{run}");
        return run;
    }
    // 帶 note 送進檢查階段，等檢查做完；回傳重新讀取的卡片（自動移動會讓版本加一）與那次檢查。
    public static async Task<(JsonNode Item, JsonNode Run)> SubmitForReview(HttpClient client, JsonNode item, int reviewStage, string note = DefaultNote)
    {
        var moved = await Move(client, item, reviewStage, note);
        var detail = await Detail(client, moved);
        var runId = detail["runs"]!.AsArray().Where(run => Id(run!, "stageId") == reviewStage).Max(run => Id(run!));
        var run = await Settled(client, runId);
        return (await Detail(client, moved), run);
    }
    // 兩種卡片的檢查階段都由這個替身通過，用來走完整條流程而不受示範檢查員的判斷影響。
    public static ControlledAi PassingReviewer() => new()
    {
        Review = (_, _) => Task.FromResult(new Review(true, "符合目前的決定", []))
    };
    public static async Task<JsonNode> Wait(HttpClient client, int runId, string status = "AwaitingApproval")
    {
        var deadline = DateTime.UtcNow.AddSeconds(10);
        JsonNode run;
        do
        {
            run = await Json(await client.GetAsync($"/api/projects/1/runs/{runId}"));
            if (run["status"]!.GetValue<string>() == status) return run;
            await Task.Delay(25);
        } while (DateTime.UtcNow < deadline);
        Assert.Fail($"工作未到達 {status}：{run}");
        return run;
    }
    public static async Task<(JsonNode Item, JsonNode Run)> Propose(HttpClient client, string title = "報表匯出", string description = "報表只做手動匯出。")
    {
        var item = await Move(client, await Create(client, title, description), Stage(await Board(client), "Story", 1));
        var detail = await Json(await client.GetAsync($"/api/projects/1/work-items/{Id(item)}"));
        return (item, await Wait(client, Id(detail["runs"]![0]!)));
    }
    public static object Approval(JsonNode item, JsonNode run) => new
    {
        version = Id(item, "version"),
        resolutions = run["proposal"]!["conflicts"]!.AsArray().Select(c => new { knowledgeId = Id(c!, "knowledgeId"), action = "keep" })
    };

}

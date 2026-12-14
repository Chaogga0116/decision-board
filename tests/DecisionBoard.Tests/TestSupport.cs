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
    protected override void ConfigureWebHost(IWebHostBuilder builder) => builder.ConfigureLogging(log => log.ClearProviders().AddProvider(Logs)).ConfigureServices(services =>
    {
        ConfigureServices?.Invoke(services);
        if (Provider is not null) { services.RemoveAll<IAiProvider>(); services.AddSingleton(Provider); }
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
    }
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
    public static async Task<JsonNode> Move(HttpClient client, JsonNode item, int stage) => await Json(await client.PostAsJsonAsync(
        $"/api/projects/1/work-items/{Id(item)}/move", new { toStageId = stage, version = Id(item, "version") }));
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

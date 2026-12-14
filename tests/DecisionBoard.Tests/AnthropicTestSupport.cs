using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using DecisionBoard.Api.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;
using static DecisionBoard.Tests.TestSupport;

namespace DecisionBoard.Tests;

// 所有真 AI 測試只走此處的記憶體處理器，不讀取外部憑證也不連網。
public class AnthropicHandler : HttpMessageHandler
{
    public ConcurrentQueue<(string Method, string Url, string Body, string? Key)> Requests { get; } = new();
    public Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>>? Respond;
    public string Output = """{"answered":true,"answer":"銀行轉帳","citations":[{"knowledgeId":2,"quote":"付款僅支援銀行轉帳"}]}""";
    public string StopReason = "end_turn";
    public int Status = 200;

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
    {
        Requests.Enqueue((request.Method.Method, request.RequestUri!.ToString(),
            request.Content is null ? "" : await request.Content.ReadAsStringAsync(token),
            request.Headers.TryGetValues("x-api-key", out var keys) ? keys.Single() :
                request.Headers.Authorization?.Parameter));
        if (Respond is not null) return await Respond(request, token);
        var response = new HttpResponseMessage((HttpStatusCode)Status);
        response.Headers.Add("retry-after", "0");
        response.Content = JsonContent.Create(Status == 200
            ? request.Method == HttpMethod.Get ? (object)new
            {
                id = "claude-opus-5-5", type = "model", display_name = "測試模型",
                created_at = "2026-01-01T00:00:00Z"
            } : new
            {
                id = "msg_test", type = "message", role = "assistant", model = "claude-opus-5-5",
                content = new[] { new { type = "text", text = Output } }, stop_reason = StopReason,
                stop_sequence = (string?)null, usage = new { input_tokens = 1, output_tokens = 1 }
            }
            : new { type = "error", error = new { type = "test_error", message = "測試錯誤" } });
        return response;
    }
}

public static class AnthropicTestSupport
{
    public const string Key = "sk-ant-test-0123456789-ABCDEF";
    public const string Model = "claude-opus-5-5";

    public static TestApp App(AnthropicHandler handler, int? timeoutSeconds = null) => new()
    {
        LogLevel = "Information",
        ConfigureServices = services =>
        {
            services.RemoveAll<HttpClient>();
            services.AddSingleton(new HttpClient(handler) { Timeout = Timeout.InfiniteTimeSpan });
            if (timeoutSeconds.HasValue)
                services.PostConfigure<AiOptions>(options => options.TimeoutSeconds = timeoutSeconds.Value);
        }
    };

    public static Task<System.Text.Json.Nodes.JsonNode> Save(HttpClient client, int projectId = 1) =>
        SaveWithKey(client, Key, projectId);

    public static async Task<System.Text.Json.Nodes.JsonNode> SaveWithKey(HttpClient client, string key, int projectId) =>
        await Json(await client.PutAsJsonAsync($"/api/projects/{projectId}/ai-credential", new { apiKey = key, model = Model }));
}

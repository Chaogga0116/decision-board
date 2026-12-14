using System.Text.Json;
using Anthropic;
using Anthropic.Exceptions;
using Anthropic.Models.Messages;
using DecisionBoard.Api.Application;
using DecisionBoard.Api.Domain;

namespace DecisionBoard.Api.Infrastructure;

// 以官方 SDK 執行一次分析或問答，保留共用 HTTP 連線並將錯誤轉成固定代碼。
public class AnthropicAiProvider(string apiKey, string model, HttpClient http, AiOptions options) : IAiProvider
{
    public string Name => "anthropic";

    public string Model => model;

    public Task<Proposal> ProposeAsync(ProposalInput input, CancellationToken cancellationToken) =>
        CreateAsync<Proposal>(AiPrompts.ProposalSystem(input.Agent), AiPrompts.Data(new
        {
            input.Item.Title, input.Item.Description, input.Agent.AllowCreateTasks,
            knowledge = AiPrompts.Knowledge(input.Knowledge)
        }), AiPrompts.ProposalSchema(), cancellationToken);

    public Task<Review> ReviewAsync(ReviewInput input, CancellationToken cancellationToken) =>
        CreateAsync<Review>(AiPrompts.ReviewSystem(input.Agent), AiPrompts.Data(new
        {
            input.Item.Title, input.Item.Description, input.ParentTitle, completed = input.Note,
            knowledge = AiPrompts.Knowledge(input.Knowledge)
        }), AiPrompts.ReviewSchema(), cancellationToken);

    public Task<Answer> AnswerAsync(AnswerInput input, CancellationToken cancellationToken) =>
        CreateAsync<Answer>(AiPrompts.Rules, AiPrompts.Data(new
        {
            input.Question, knowledge = AiPrompts.Knowledge(input.Knowledge)
        }), AiPrompts.AnswerSchema(), cancellationToken);

    public Task TestAsync(CancellationToken cancellationToken) => ExecuteAsync(async (client, token) =>
    {
        await client.Models.Retrieve(model, cancellationToken: token);
        return true;
    }, cancellationToken);

    private Task<T> CreateAsync<T>(string system, string data, Dictionary<string, JsonElement> schema,
        CancellationToken cancellationToken) => ExecuteAsync(async (client, token) =>
    {
        var message = await client.Messages.Create(new MessageCreateParams
        {
            Model = model, MaxTokens = 16000, System = system,
            Messages = [new UserMessageParam(data)],
            OutputConfig = new() { Effort = Effort.Medium, Format = new JsonOutputFormat { Schema = schema } }
        }, token);
        var json = JsonSerializer.SerializeToElement(message);
        var reason = json.GetProperty("stop_reason").GetString();
        if (reason == "refusal") throw Failure(ErrorCodes.AiRefused);
        if (reason == "max_tokens") throw Failure(ErrorCodes.AiTruncated);
        var text = json.GetProperty("content").EnumerateArray()
            .FirstOrDefault(block => block.GetProperty("type").GetString() == "text");
        if (text.ValueKind == JsonValueKind.Undefined) throw Failure(ErrorCodes.AiInvalidOutput);
        return JsonSerializer.Deserialize<T>(text.GetProperty("text").GetString()!, ApiJson.Json)
            ?? throw Failure(ErrorCodes.AiInvalidOutput);
    }, cancellationToken);

    private async Task<T> ExecuteAsync<T>(Func<AnthropicClient, CancellationToken, Task<T>> call,
        CancellationToken cancellationToken)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(options.TimeoutSeconds));
        try
        {
            var client = new AnthropicClient
            {
                ApiKey = apiKey, BaseUrl = "https://api.anthropic.com", HttpClient = http,
                Timeout = TimeSpan.FromSeconds(options.TimeoutSeconds)
            };
            return await call(client, timeout.Token).WaitAsync(timeout.Token);
        }
        catch (DomainException) { throw; }
        catch (Exception exception)
        {
            cancellationToken.ThrowIfCancellationRequested();
            throw Failure(exception switch
            {
                AnthropicUnauthorizedException or AnthropicForbiddenException => ErrorCodes.AiCredentialInvalid,
                AnthropicRateLimitException => ErrorCodes.AiRateLimited,
                TaskCanceledException or OperationCanceledException => ErrorCodes.AiTimeout,
                Anthropic5xxException or AnthropicIOException or HttpRequestException => ErrorCodes.AiUnavailable,
                JsonException => ErrorCodes.AiInvalidOutput,
                AnthropicServiceException => ErrorCodes.AiFailed,
                _ => ErrorCodes.AiFailed
            });
        }
    }

    private static DomainException Failure(string code) => new(code, 502, "AI 無法完成請求，請依錯誤代碼處理");
}

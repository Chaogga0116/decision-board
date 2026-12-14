using System.Net.Http.Json;
using System.Text;
using DecisionBoard.Api.Application;
using DecisionBoard.Api.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.AspNetCore.DataProtection.KeyManagement;
using Microsoft.AspNetCore.DataProtection.Repositories;
using Microsoft.Extensions.Options;
using static DecisionBoard.Tests.TestSupport;
using static DecisionBoard.Tests.AnthropicTestSupport;

namespace DecisionBoard.Tests;

public class AiCredentialTests
{
    [Fact]
    public async Task ConfiguredModels_ReplaceDefaultsAndTimeoutUsesFinalSettings()
    {
        using var app = App(new());
        app.Settings["Ai:Models:0"] = "claude-custom";
        app.Settings["Ai:TimeoutSeconds"] = "7";
        using var client = await app.Login();
        await Error(await client.PutAsJsonAsync("/api/projects/1/ai-credential", new { apiKey = Key, model = Model }),
            400, "validation_failed");
        var result = await Json(await client.PutAsJsonAsync("/api/projects/1/ai-credential",
            new { apiKey = Key, model = "claude-custom" }));
        Assert.Equal(new[] { "claude-custom" }, result["availableModels"]!.AsArray().Select(model => model!.ToString()));
        using var scope = app.Services.CreateScope();
        Assert.Equal(7, scope.ServiceProvider.GetRequiredService<IOptions<AiOptions>>().Value.TimeoutSeconds);
    }

    [Fact]
    public void KeyRing_UsesFinalDatabaseConfiguration()
    {
        using var app = App(new());
        var options = app.Services.GetRequiredService<IOptions<KeyManagementOptions>>().Value;
        var repository = Assert.IsType<FileSystemXmlRepository>(options.XmlRepository);
        Assert.Equal(Path.Combine(Path.GetDirectoryName(app.DatabasePath)!, "keys"), repository.Directory.FullName);
    }

    [Theory]
    [MemberData(nameof(AccessCases))]
    public async Task FourRoutes_RequireOwner(string? user, int status, string method)
    {
        using var app = App(new());
        using var client = user is null ? app.CreateClient() : await app.Login(user);
        var code = status == 401 ? "unauthorized" : status == 403 ? "forbidden" : "not_found";
        var path = "/api/projects/1/ai-credential";
        var response = method switch
        {
            "GET" => await client.GetAsync(path),
            "PUT" => await client.PutAsJsonAsync(path, new { apiKey = Key, model = Model }),
            "DELETE" => await client.DeleteAsync(path),
            _ => await client.PostAsync(path + "/test", null)
        };
        await Error(response, status, code);
    }

    public static IEnumerable<object?[]> AccessCases() =>
        new (string? User, int Status)[] { ("zhe", 403), ("mei", 403), ("ming", 404), (null, 401) }
            .SelectMany(access => new[] { "GET", "PUT", "DELETE", "POST" }
                .Select(method => new object?[] { access.User, access.Status, method }));

    [Fact]
    public async Task SaveTestReplaceDelete_NoPlaintextOrCiphertextLeak()
    {
        var handler = new AnthropicHandler();
        using var app = App(handler);
        using var client = await app.Login();
        var empty = await Json(await client.GetAsync("/api/projects/1/ai-credential"));
        Assert.Equal("demo", empty["provider"]!.ToString());
        foreach (var field in new[] { "model", "keyLast4", "updatedAt" }) Assert.Null(empty[field]);
        Assert.Equal(new[] { Model, "claude-sonnet-5-5", "claude-haiku-5-5" },
            empty["availableModels"]!.AsArray().Select(value => value!.ToString()));
        await Error(await client.PostAsync("/api/projects/1/ai-credential/test", null), 409, "credential_not_set");
        var saved = await Save(client);
        Assert.Equal("anthropic", saved["provider"]!.ToString());
        Assert.Equal(Key[^4..], saved["keyLast4"]!.ToString());
        Assert.Equal(new[] { Model, "claude-sonnet-5-5", "claude-haiku-5-5" },
            saved["availableModels"]!.AsArray().Select(value => value!.ToString()));
        string encrypted;
        using (var scope = app.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<BoardDb>();
            var credential = await db.AiCredentials.SingleAsync();
            encrypted = credential.EncryptedKey;
            Assert.DoesNotContain(Key, encrypted);
            Assert.Equal(1, credential.UpdatedById);
            Assert.InRange(credential.UpdatedAt, DateTime.UtcNow.AddMinutes(-1), DateTime.UtcNow);
        }
        var raw = await File.ReadAllBytesAsync(app.DatabasePath);
        Assert.DoesNotContain(Key, Encoding.UTF8.GetString(raw));
        Assert.DoesNotContain(Key, Encoding.Unicode.GetString(raw));
        var tested = await Json(await client.PostAsync("/api/projects/1/ai-credential/test", null));
        Assert.True(tested["ok"]!.GetValue<bool>());
        var request = Assert.Single(handler.Requests);
        Assert.Equal("GET", request.Method);
        Assert.Equal("https://api.anthropic.com/v1/models/" + Model, request.Url);
        Assert.Equal(Key, request.Key);
        using (var scope = app.Services.CreateScope())
            Assert.Empty(scope.ServiceProvider.GetRequiredService<HttpClient>().DefaultRequestHeaders);
        var changed = await SaveWithKey(client, Key + "new", 1);
        var read = await Json(await client.GetAsync("/api/projects/1/ai-credential"));
        var deleted = await Json(await client.DeleteAsync("/api/projects/1/ai-credential"));
        var after = await Json(await client.GetAsync("/api/projects/1/ai-credential"));
        var (item, run) = await Propose(client);
        Assert.Equal("demo", run["provider"]!.ToString());
        var answer = await Json(await client.PostAsJsonAsync("/api/projects/1/ask", new { question = "銀行轉帳付款" }));
        Assert.Equal("demo", answer["provider"]!.ToString());
        foreach (var response in new[] { saved, tested, changed, read, deleted, after, item, run, answer })
        {
            Assert.DoesNotContain(Key, response.ToJsonString());
            Assert.DoesNotContain(encrypted, response.ToJsonString());
        }
        Assert.Equal(3, app.Logs.Messages.Count(message => message.Contains("操作人 1") && message.Contains("AI 憑證")));
        foreach (var message in app.Logs.Messages.Where(message => message.Contains("操作人 1") &&
            message.Contains("AI 憑證"))) Assert.DoesNotContain(Key[^4..], message);
        foreach (var entry in app.Logs.Entries)
        {
            var log = entry.Message + entry.Exception;
            Assert.DoesNotContain(Key, log);
            Assert.DoesNotContain(encrypted, log);
        }
    }

    [Fact]
    public async Task CiphertextMovedToOtherProject_CannotDecryptOrFallback()
    {
        var handler = new AnthropicHandler();
        using var app = App(handler);
        using var client = await app.Login();
        using var other = await app.Login("ming");
        await Save(client);
        await Save(other, 2);
        using (var scope = app.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<BoardDb>();
            var cipher = (await db.AiCredentials.SingleAsync(credential => credential.ProjectId == 1)).EncryptedKey;
            await db.AiCredentials.Where(credential => credential.ProjectId == 2)
                .ExecuteUpdateAsync(update => update.SetProperty(credential => credential.EncryptedKey, cipher));
        }
        var tested = await Json(await other.PostAsync("/api/projects/2/ai-credential/test", null));
        Assert.False(tested["ok"]!.GetValue<bool>());
        Assert.Equal("ai_credential_invalid", tested["errorCode"]!.ToString());
        await Error(await other.PostAsJsonAsync("/api/projects/2/ask", new { question = "請假提前" }), 502, "ai_credential_invalid");
        Assert.Empty(handler.Requests);
    }

    [Theory]
    [InlineData("wrong-secret-value")]
    [InlineData("sk-ant-short")]
    [InlineData("sk-ant-12345678901234!")]
    [InlineData("sk-ant-12345678901234\n")]
    public async Task InvalidKey_DoesNotEchoInput(string key)
    {
        using var app = App(new());
        using var client = await app.Login();
        var response = await client.PutAsJsonAsync("/api/projects/1/ai-credential", new { apiKey = key, model = Model });
        await Error(response, 400, "validation_failed");
        Assert.DoesNotContain(key, await response.Content.ReadAsStringAsync());
        Assert.DoesNotContain(app.Logs.Messages, message => message.Contains(key));
    }

    [Fact]
    public async Task InvalidLengthOrModel_RejectsAndKeepsSavedCredential()
    {
        using var app = App(new());
        using var client = await app.Login();
        var before = (await Save(client)).ToJsonString();
        foreach (var request in new[]
        {
            new { apiKey = "sk-ant-" + new string('x', 300), model = Model },
            new { apiKey = Key, model = "unknown" }
        })
            await Error(await client.PutAsJsonAsync("/api/projects/1/ai-credential", request), 400, "validation_failed");
        Assert.Equal(before, (await Json(await client.GetAsync("/api/projects/1/ai-credential"))).ToJsonString());
    }

    [Fact]
    public async Task Test_UsesQuestionRateLimit()
    {
        var handler = new AnthropicHandler();
        using var app = App(handler);
        app.AskLimit = 1;
        using var client = await app.Login();
        await Save(client);
        await Json(await client.PostAsJsonAsync("/api/projects/1/ask", new { question = "尚無資料" }));
        await Error(await client.PostAsync("/api/projects/1/ai-credential/test", null), 429, "rate_limited");
        Assert.Empty(handler.Requests);
    }

    [Theory]
    [InlineData(20)]
    [InlineData(300)]
    public async Task ExactKeyLengthBoundaries_AreAccepted(int length)
    {
        using var app = App(new());
        using var client = await app.Login();
        var key = "sk-ant-" + new string('a', length - 7);
        Assert.Equal("anthropic", (await SaveWithKey(client, key, 1))["provider"]!.ToString());
    }

    [Theory]
    [InlineData(401, "ai_credential_invalid")]
    [InlineData(429, "ai_rate_limited")]
    public async Task TestFailure_ReturnsFalseAndSafeCode(int status, string code)
    {
        using var app = App(new() { Status = status });
        using var client = await app.Login();
        await Save(client);
        var result = await Json(await client.PostAsync("/api/projects/1/ai-credential/test", null));
        Assert.False(result["ok"]!.GetValue<bool>());
        Assert.Equal(code, result["errorCode"]!.ToString());
        Assert.DoesNotContain(Key, result.ToJsonString());
    }
}

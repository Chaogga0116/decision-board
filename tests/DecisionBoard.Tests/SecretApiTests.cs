using System.Net.Http.Json;
using static DecisionBoard.Tests.TestSupport;

namespace DecisionBoard.Tests;

public class SecretApiTests
{
    [Fact]
    public async Task SecretQuestionAndDecision_AreRejectedWithoutSaving()
    {
        using var app = new TestApp();
        using var client = await app.Login();
        await Error(await client.PostAsJsonAsync("/api/projects/1/ask",
            new { question = "password=abcdef123456" }), 422, "secret_detected");
        var gaps = await Json(await client.GetAsync("/api/projects/1/knowledge/gaps"));
        Assert.Empty(gaps.AsArray());
        await Error(await client.PostAsJsonAsync("/api/projects/1/knowledge",
            new { title = "測試", body = "password=abcdef123456" }), 422, "secret_detected");
    }

    [Fact]
    public async Task SecretCard_FailsBeforeProvider()
    {
        using var app = new TestApp();
        using var client = await app.Login();
        var item = await Move(client, await Create(client, "疑似金鑰", "sk-12345678901234567890"),
            Stage(await Board(client), "Story", 1));
        var detail = await Json(await client.GetAsync($"/api/projects/1/work-items/{Id(item)}"));
        var run = await Wait(client, Id(detail["runs"]![0]!), "Failed");
        Assert.Equal("secret_detected", run["errorCode"]!.ToString());
    }

    [Fact]
    public async Task CredentialRoutes_RequireOwner()
    {
        using var app = new TestApp();
        using var client = await app.Login("zhe");
        await Error(await client.GetAsync("/api/projects/1/ai-credential"), 403, "forbidden");
    }
}

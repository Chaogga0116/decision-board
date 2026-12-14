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

public class AuthTests : IClassFixture<TestApp>
{
    private readonly TestApp app;

    public AuthTests(TestApp app) => this.app = app;

    [Fact]
    public async Task BadCredentials_IdenticalAndLimited()
    {
        using var app = new TestApp { LoginLimit = 2 };
        using var client = app.CreateClient(new() { AllowAutoRedirect = false });
        var random = Convert.ToHexString(RandomNumberGenerator.GetBytes(16));
        var first = await client.PostAsJsonAsync("/api/auth/login", new { userName = "an", password = random });
        var second = await client.PostAsJsonAsync("/api/auth/login", new { userName = "unknown", password = random });
        await TestSupport.Error(first, 401, "invalid_credentials");
        await TestSupport.Error(second, 401, "invalid_credentials");
        Assert.Equal(await first.Content.ReadAsStringAsync(), await second.Content.ReadAsStringAsync());
        Assert.DoesNotContain(app.Password, await first.Content.ReadAsStringAsync());
        await TestSupport.Error(await client.PostAsJsonAsync("/api/auth/login", new { userName = "an", password = random }), 429, "rate_limited");
    }

    [Fact]
    public async Task UserQuestionLimit_Returns429()
    {
        using var app = new TestApp { AskLimit = 1 };
        using var client = await app.Login();
        await TestSupport.Json(await client.PostAsJsonAsync("/api/projects/1/ask", new { question = "付款" }));
        await TestSupport.Error(await client.PostAsJsonAsync("/api/projects/1/ask", new { question = "付款" }), 429, "rate_limited");
    }

    [Fact]
    public async Task LoginCookieLogoutAndUtc_Correct()
    {
        using var client = app.CreateClient(new() { AllowAutoRedirect = false });
        var response = await client.PostAsJsonAsync("/api/auth/login", new { userName = "an", password = app.Password });
        await Json(response);
        var cookie = Assert.Single(response.Headers.GetValues("Set-Cookie"));
        Assert.Contains("httponly", cookie.ToLowerInvariant());
        Assert.Contains("samesite=strict", cookie.ToLowerInvariant());
        Assert.DoesNotContain(app.Password, cookie);
        Assert.Equal("an", (await Json(await client.GetAsync("/api/auth/me")))["userName"]!.ToString());
        var item = await Create(client);
        Assert.EndsWith("Z", item["createdAt"]!.ToString());
        var detail = await Json(await client.GetAsync($"/api/projects/1/work-items/{Id(item)}"));
        Assert.Equal("Story", detail["kind"]!.ToString());
        Assert.EndsWith("Z", detail["createdAt"]!.ToString());
        await Json(await client.PostAsJsonAsync("/api/auth/logout", new { }));
        await Error(await client.GetAsync("/api/auth/me"), 401, "unauthorized");
        Assert.DoesNotContain(app.Logs.Messages, message => message.Contains(app.Password, StringComparison.Ordinal));
    }
}

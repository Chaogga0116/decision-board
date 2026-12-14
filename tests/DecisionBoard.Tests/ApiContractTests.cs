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

public class ApiContractTests : IClassFixture<TestApp>
{
    private readonly TestApp app;

    public ApiContractTests(TestApp app) => this.app = app;

    [Fact]
    public async Task InvalidFields_ValidationProblem()
    {
        using var client = await app.Login();
        foreach (var title in new[] { "   ", new string('字', 201) })
            await Error(await client.PostAsJsonAsync("/api/projects/1/work-items", new { kind = "Story", title, description = "" }), 400, "validation_failed");
        await Error(await client.PostAsJsonAsync("/api/projects/1/ask", new { question = " " }), 400, "validation_failed");
        await Error(await client.PostAsJsonAsync("/api/projects/1/ask", new { question = new string('字', 501) }), 400, "validation_failed");
    }

    [Fact]
    public async Task NonJsonWrite_UnsupportedMediaType()
    {
        using var client = await app.Login();
        await Error(await client.PostAsync("/api/auth/logout", new StringContent("內容")), 415, "validation_failed");
        Assert.Equal("an", (await Json(await client.GetAsync("/api/auth/me")))["userName"]!.ToString());
    }

    [Theory]
    [InlineData(9)]
    [InlineData(-1)]
    public async Task UnknownItemKind_ValidationProblem(int kind)
    {
        using var client = await app.Login();
        await Error(await client.PostAsJsonAsync("/api/projects/1/work-items", new { kind, title = "卡片", description = "內容" }), 400, "validation_failed");
    }

    [Fact]
    public void AnswerJson_UsesContractFieldName()
    {
        var node = System.Text.Json.JsonSerializer.SerializeToNode(Answer.NotFound(), new System.Text.Json.JsonSerializerOptions(System.Text.Json.JsonSerializerDefaults.Web))!;
        Assert.Equal("查不到", node["answer"]?.GetValue<string>());
    }

    [Fact]
    public async Task MissingVersionAndInvalidBody_ValidationProblem()
    {
        using var client = await app.Login();
        var (item, run) = await Propose(client);
        await Error(await client.PostAsJsonAsync($"/api/projects/1/work-items/{Id(item)}/move", new { toStageId = 1 }), 400, "validation_failed");
        await Error(await client.PatchAsJsonAsync($"/api/projects/1/work-items/{Id(item)}", new { title = "標題", description = "內容" }), 400, "validation_failed");
        await Error(await client.PostAsJsonAsync($"/api/projects/1/runs/{Id(run)}/approve", new { resolutions = Array.Empty<object>() }), 400, "validation_failed");
        await Error(await client.PostAsJsonAsync($"/api/projects/1/runs/{Id(run)}/reject", new { version = Id(item, "version"), note = " " }), 400, "validation_failed");
        await Error(await client.PostAsJsonAsync($"/api/projects/1/runs/{Id(run)}/reject", new { version = Id(item, "version"), note = new string('字', 501) }), 400, "validation_failed");
        await Error(await client.PostAsJsonAsync("/api/projects/1/work-items", new { kind = "Story", title = "標題", description = new string('字', 8001) }), 400, "validation_failed");
        using var content = new StringContent("{", System.Text.Encoding.UTF8, "application/json");
        await Error(await client.PostAsync("/api/projects/1/ask", content), 400, "validation_failed");
        var detail = await Json(await client.GetAsync($"/api/projects/1/work-items/{Id(item)}"));
        Assert.Equal(Id(item, "version"), Id(detail, "version"));
        Assert.Equal("AwaitingApproval", (await Wait(client, Id(run)))["status"]!.ToString());
    }

    [Fact]
    public async Task Swagger_AllEndpointsHaveChineseSummary()
    {
        using var client = app.CreateClient();
        var document = await Json(await client.GetAsync("/swagger/v1/swagger.json"));
        Assert.Contains("DecisionBoard", document["info"]!["title"]!.ToString());
        foreach (var path in document["paths"]!.AsObject()) foreach (var operation in path.Value!.AsObject())
            Assert.Matches("[\u4e00-\u9fff]", operation.Value!["summary"]!.ToString());
    }

    [Theory]
    [InlineData("logout")]
    [InlineData("retry")]
    public async Task A3_EmptyPostAccepted(string operation)
    {
        using var app = new TestApp();
        using var client = await app.Login();
        if (operation == "logout")
        {
            await Json(await client.PostAsync("/api/auth/logout", null));
            await Error(await client.GetAsync("/api/auth/me"), 401, "unauthorized");
            return;
        }
        var (item, run) = await Propose(client);
        await Json(await client.PostAsJsonAsync($"/api/projects/1/runs/{Id(run)}/reject",
            new { version = Id(item, "version"), note = "調整" }));
        var retry = await Json(await client.PostAsync($"/api/projects/1/work-items/{Id(item)}/runs", null));
        await Wait(client, Id(retry));
    }

    [Fact]
    public async Task A4_AllFifteenOperationsHaveSuccessAndProblemSchemas()
    {
        using var app = new TestApp();
        using var client = app.CreateClient();
        var document = await Json(await client.GetAsync("/swagger/v1/swagger.json"));
        var operations = document["paths"]!.AsObject().SelectMany(path => path.Value!.AsObject()).ToArray();
        Assert.Equal(31, operations.Length);
        foreach (var operation in operations)
        {
            var responses = operation.Value!["responses"]!;
            Assert.NotNull(responses["200"]?["content"]?["application/json"]?["schema"]);
            Assert.NotNull(responses["500"]?["content"]?["application/problem+json"]?["schema"]);
        }
        using var authenticated = await app.Login();
        var knowledge = await Json(await authenticated.GetAsync("/api/projects/1/knowledge"));
        Assert.Equal("小安", knowledge[0]!["decidedBy"]!.ToString());
        Assert.True(knowledge[0]!.AsObject().ContainsKey("sourceWorkItemNumber"));
        var answer = await Json(await authenticated.PostAsJsonAsync("/api/projects/1/ask", new { question = "付款銀行轉帳" }));
        foreach (var citation in answer["citations"]!.AsArray())
        {
            foreach (var field in new[] { "knowledgeId", "title", "quote", "decidedAt", "decidedBy", "sourceWorkItemNumber", "isCurrent" })
                Assert.True(citation!.AsObject().ContainsKey(field), field);
        }
    }
}

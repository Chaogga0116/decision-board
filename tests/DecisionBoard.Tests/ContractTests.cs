using System.Net.Http.Json;
using DecisionBoard.Api.Domain;
using DecisionBoard.Api.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using static DecisionBoard.Tests.CoreTests;

namespace DecisionBoard.Tests;

public class ContractTests : IClassFixture<TestApp>
{
    private readonly TestApp app;
    public ContractTests(TestApp app) => this.app = app;
    [Fact]
    public async Task NonJsonWrite_UnsupportedMediaType()
    {
        using var client = await app.Login();
        await Error(await client.PostAsync("/api/auth/logout", new StringContent("內容")), 415, "validation_failed");
        Assert.Equal("an", (await Json(await client.GetAsync("/api/auth/me")))["userName"]!.ToString());
    }
    [Fact]
    public async Task NullConflictResolution_ValidationAndNoChange()
    {
        using var client = await app.Login();
        var (item, run) = await Propose(client, "付款銀行轉帳", "付款僅支援銀行轉帳，暫不接信用卡。");
        await Error(await client.PostAsJsonAsync($"/api/projects/1/runs/{Id(run)}/approve", new { version = Id(item, "version"), resolutions = new object?[] { null } }), 422, "conflict_unresolved");
        Assert.Equal("AwaitingApproval", (await Wait(client, Id(run)))["status"]!.ToString());
    }
    [Fact]
    public async Task ReenterAgentStage_FourthRunRefused()
    {
        using var client = await app.Login();
        var board = await Board(client);
        var item = await Create(client);
        for (var i = 0; i < 3; i++)
        {
            item = await Move(client, item, Stage(board, "Story", 1));
            var detail = await Json(await client.GetAsync($"/api/projects/1/work-items/{Id(item)}"));
            await Wait(client, Id(detail["runs"]![0]!));
            item = await Move(client, item, Stage(board, "Story", 0));
        }
        await Error(await client.PostAsJsonAsync($"/api/projects/1/work-items/{Id(item)}/move", new { version = Id(item, "version"), toStageId = Stage(board, "Story", 1) }), 409, "run_limit_reached");
        var after = await Json(await client.GetAsync($"/api/projects/1/work-items/{Id(item)}"));
        Assert.Equal(3, after["runs"]!.AsArray().Count);
        Assert.Equal(Id(item, "stageId"), Id(after, "stageId"));
        Assert.Equal(Id(item, "version"), Id(after, "version"));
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
    public async Task BackwardAndCompletedStory_RespectTransitions()
    {
        using var client = await app.Login();
        var board = await Board(client);
        var (item, run) = await Propose(client);
        item = await Move(client, item, Stage(board, "Story", 0));
        Assert.Equal("Stale", (await Wait(client, Id(run), "Stale"))["status"]!.ToString());
        item = await Move(client, item, Stage(board, "Story", 1));
        var detail = await Json(await client.GetAsync($"/api/projects/1/work-items/{Id(item)}"));
        run = await Wait(client, Id(detail["runs"]![0]!));
        item = await Json(await client.PostAsJsonAsync($"/api/projects/1/runs/{Id(run)}/approve", Approval(item, run)));
        detail = await Json(await client.GetAsync($"/api/projects/1/work-items/{Id(item)}"));
        var task = detail["children"]![0]!;
        Assert.Equal(Id(item), Id(task, "parentId"));
        Assert.Equal(Stage(board, "Task", 0), Id(task, "stageId"));
        task = await Move(client, task, Stage(board, "Task", 1));
        task = await Move(client, task, Stage(board, "Task", 0));
        task = await Move(client, task, Stage(board, "Task", 1));
        await Move(client, task, Stage(board, "Task", 2));
        item = await Move(client, item, Stage(board, "Story", 2));
        item = await Move(client, item, Stage(board, "Story", 3));
        item = await Move(client, item, Stage(board, "Story", 4));
        var response = await client.PostAsJsonAsync($"/api/projects/1/work-items/{Id(item)}/move", new { version = Id(item, "version"), toStageId = Stage(board, "Story", 3) });
        await Error(response, 409, "transition_not_allowed");
        Assert.Empty(System.Text.Json.Nodes.JsonNode.Parse(await response.Content.ReadAsStringAsync())!["allowedStages"]!.AsArray());
    }
    [Fact]
    public async Task ConflictActions_RejectUnknownDuplicateAndInvalidAction()
    {
        using var client = await app.Login();
        var (item, run) = await Propose(client, "付款銀行轉帳", "付款僅支援銀行轉帳，暫不接信用卡。");
        foreach (var resolutions in new[] {
            new[] { new { knowledgeId = 2, action = "delete" } },
            new[] { new { knowledgeId = 2, action = "keep" }, new { knowledgeId = 2, action = "keep" } },
            new[] { new { knowledgeId = 2, action = "keep" }, new { knowledgeId = 9999, action = "keep" } } })
        {
            var response = await client.PostAsJsonAsync($"/api/projects/1/runs/{Id(run)}/approve", new { version = Id(item, "version"), resolutions });
            await Error(response, 422, "conflict_unresolved");
            Assert.NotNull(System.Text.Json.Nodes.JsonNode.Parse(await response.Content.ReadAsStringAsync())!["missing"]);
        }
        Assert.Equal("AwaitingApproval", (await Wait(client, Id(run)))["status"]!.ToString());
    }
    [Fact]
    public async Task ApproveAfterAgentPermissionRevoked_NoTasks()
    {
        using var client = await app.Login();
        var (item, run) = await Propose(client);
        Assert.NotEmpty(run["proposal"]!["tasks"]!.AsArray());
        using var scope = app.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<BoardDb>();
        await db.Agents.Where(a => a.ProjectId == 1).ExecuteUpdateAsync(s => s.SetProperty(a => a.AllowCreateTasks, false));
        try
        {
            await Json(await client.PostAsJsonAsync($"/api/projects/1/runs/{Id(run)}/approve", Approval(item, run)));
            Assert.Empty((await Json(await client.GetAsync($"/api/projects/1/work-items/{Id(item)}")))["children"]!.AsArray());
        }
        finally { await db.Agents.Where(a => a.ProjectId == 1).ExecuteUpdateAsync(s => s.SetProperty(a => a.AllowCreateTasks, true)); }
    }
    [Fact]
    public async Task Swagger_AllEndpointsHaveChineseSummary()
    {
        using var client = app.CreateClient();
        var document = await Json(await client.GetAsync("/swagger/v1/swagger.json"));
        Assert.Contains("來龍去脈", document["info"]!["title"]!.ToString());
        foreach (var path in document["paths"]!.AsObject()) foreach (var operation in path.Value!.AsObject())
            Assert.Matches("[\u4e00-\u9fff]", operation.Value!["summary"]!.ToString());
    }
}

[CollectionDefinition("主控台", DisableParallelization = true)]
public class ConsoleCollection;
[Collection("主控台")]
public class SeedPasswordTests
{
    [Fact]
    public async Task GeneratedPassword_ConsoleOnceNeverLogger()
    {
        var original = Console.Out;
        using var output = new StringWriter();
        var first = new TestApp { ConfigurePassword = false, DeleteDatabase = false, LogLevel = "Information" };
        string generated;
        try
        {
            Console.SetOut(output);
            using var client = first.CreateClient();
            var line = Assert.Single(output.ToString().Split(Environment.NewLine, StringSplitOptions.RemoveEmptyEntries));
            generated = line.Split('：')[1];
            Assert.Equal(16, generated.Length);
            await Json(await client.PostAsJsonAsync("/api/auth/login", new { userName = "an", password = generated }));
            Assert.DoesNotContain(first.Logs.Messages, m => m.Contains(generated, StringComparison.Ordinal));
        }
        finally { Console.SetOut(original); first.Dispose(); }
        using var second = new TestApp { DatabasePath = first.DatabasePath, ConfigurePassword = false, LogLevel = "Information" };
        try
        {
            output.GetStringBuilder().Clear();
            Console.SetOut(output);
            using var client = second.CreateClient();
            await Json(await client.PostAsJsonAsync("/api/auth/login", new { userName = "an", password = generated }));
            Assert.Equal("", output.ToString());
            Assert.DoesNotContain(second.Logs.Messages, m => m.Contains(generated, StringComparison.Ordinal));
        }
        finally { Console.SetOut(original); }
    }
}

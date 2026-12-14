using System.Net.Http.Json;
using DecisionBoard.Api.Domain;
using DecisionBoard.Api.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using static DecisionBoard.Tests.TestSupport;
using static DecisionBoard.Tests.AnthropicTestSupport;

namespace DecisionBoard.Tests;

public class SecretScannerTests
{
    [Theory]
    [InlineData("API_KEY=abcd1234efgh")]
    [InlineData("apikey: abcd1234efgh")]
    [InlineData("api-key: abcd1234efgh")]
    [InlineData("DB_PASSWORD=Hunter2xyz")]
    [InlineData("client_secret=abcd1234efgh")]
    [InlineData("access_token=abcd1234efgh")]
    [InlineData("\"password\": \"Hunter2xyz\"")]
    [InlineData("'secret': 'abcd1234efgh'")]
    [InlineData("password=\"Hunter2xyz\"")]
    public void CommonAssignments_AreDetected(string text) => Assert.True(SecretScanner.ContainsSecret(text));

    [Theory]
    [InlineData("max_tokens=16000")]
    [InlineData("tokens: 160000")]
    [InlineData("token_count=123456")]
    [InlineData("\"密碼\": \"請輸入新密碼\"")]
    public void NonSecretAssignments_AreAllowed(string text) => Assert.False(SecretScanner.ContainsSecret(text));

    [Theory]
    [InlineData("sk-1234567890123")]
    [InlineData("AKIA1234567890ABCDEF")]
    [InlineData("ghp_1234567890")]
    [InlineData("github_pat_1234567890")]
    [InlineData("-----BEGIN RSA PRIVATE KEY-----")]
    [InlineData("-----BEGIN PRIVATE KEY-----")]
    [InlineData("password: abcdef")]
    [InlineData("passwd：abcdef")]
    [InlineData("pwd=abcdef")]
    [InlineData("密碼：abcdef")]
    [InlineData("secret=abcdef")]
    [InlineData("token:abcdef")]
    [InlineData("API key = abcdef")]
    public void SecretPatterns_AreDetected(string text) => Assert.True(SecretScanner.ContainsSecret(text));

    [Theory]
    [InlineData("密碼長度至少 8 碼")]
    [InlineData("請重設密碼")]
    [InlineData("token 用量")]
    [InlineData("登入時輸入密碼：畫面要遮住")]
    [InlineData("登入時輸入密碼： 畫面要遮住")]
    [InlineData("password=abcde")]
    [InlineData("sk-123456789012")]
    [InlineData("password：\n畫面要遮住")]
    public void SafeSentences_AreAllowed(string text) => Assert.False(SecretScanner.ContainsSecret(text));

    [Theory]
    [InlineData("title")]
    [InlineData("description")]
    [InlineData("agent")]
    [InlineData("skill")]
    [InlineData("knowledge")]
    [InlineData("relatedQuestion")]
    public async Task EveryProposalText_IsScannedBeforeHttp(string target)
    {
        var handler = new AnthropicHandler();
        using var app = App(handler);
        using var client = await app.Login();
        await Save(client);
        using (var scope = app.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<BoardDb>();
            if (target == "agent")
                await db.Agents.Where(agent => agent.ProjectId == 1)
                    .ExecuteUpdateAsync(update => update.SetProperty(agent => agent.Instructions, Key));
            if (target == "skill")
                await db.Skills.Where(skill => skill.ProjectId == 1)
                    .ExecuteUpdateAsync(update => update.SetProperty(skill => skill.Instructions, Key));
            if (target is "knowledge" or "relatedQuestion")
            {
                var entry = await db.KnowledgeEntries.SingleAsync(entry => entry.Id == 2);
                if (target == "knowledge") entry.Body += Key;
                else entry.RelatedQuestion = Key;
                await db.SaveChangesAsync();
            }
        }
        var item = await Create(client, target == "title" ? Key : "付款銀行轉帳",
            target == "description" ? Key : "付款銀行轉帳調整。");
        item = await Move(client, item, Stage(await Board(client), "Story", 1));
        var detail = await Json(await client.GetAsync($"/api/projects/1/work-items/{Id(item)}"));
        var run = await Wait(client, Id(detail["runs"]![0]!), "Failed");
        Assert.Equal("secret_detected", run["errorCode"]!.ToString());
        Assert.Null(run["proposal"]);
        Assert.Empty(handler.Requests);
    }

    [Theory]
    [InlineData("question")]
    [InlineData("title")]
    [InlineData("body")]
    [InlineData("relatedQuestion")]
    public async Task EveryAnswerText_IsScannedWithoutSavingQuestion(string target)
    {
        var handler = new AnthropicHandler();
        using var app = App(handler);
        using var client = await app.Login();
        await Save(client);
        using (var scope = app.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<BoardDb>();
            var entry = await db.KnowledgeEntries.SingleAsync(entry => entry.Id == 2);
            if (target == "title") entry.Title += Key;
            if (target == "body") entry.Body += Key;
            if (target == "relatedQuestion") entry.RelatedQuestion = Key;
            await db.SaveChangesAsync();
        }
        await Error(await client.PostAsJsonAsync("/api/projects/1/ask",
            new { question = target == "question" ? Key : "付款銀行轉帳" }), 422, "secret_detected");
        using var check = app.Services.CreateScope();
        Assert.Empty(await check.ServiceProvider.GetRequiredService<BoardDb>().QaRecords.ToListAsync());
        Assert.Empty(handler.Requests);
    }

    [Theory]
    [InlineData("title")]
    [InlineData("body")]
    public async Task ManualDecision_SecretIsNeverSaved(string field)
    {
        using var app = App(new());
        using var client = await app.Login();
        await Error(await client.PostAsJsonAsync("/api/projects/1/knowledge", new
        {
            title = field == "title" ? Key : "安全標題", body = field == "body" ? Key : "安全內文"
        }), 422, "secret_detected");
        using var scope = app.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<BoardDb>();
        Assert.False(await db.KnowledgeEntries.AnyAsync(entry => entry.Title.Contains(Key) || entry.Body.Contains(Key)));
    }
}

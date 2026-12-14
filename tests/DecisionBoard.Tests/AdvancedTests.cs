using System.Net.Http.Json;
using System.Text.Json.Nodes;
using DecisionBoard.Api.Domain;
using DecisionBoard.Api.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using static DecisionBoard.Tests.CoreTests;

namespace DecisionBoard.Tests;

public class ControlledAi : IAiProvider
{
    public string Name => "demo";
    public Func<ProposalInput, CancellationToken, Task<Proposal>>? Propose;
    public Func<AnswerInput, CancellationToken, Task<Answer>>? Answer;
    public readonly TaskCompletionSource Started = new(TaskCreationOptions.RunContinuationsAsynchronously);
    public readonly TaskCompletionSource Release = new(TaskCreationOptions.RunContinuationsAsynchronously);
    public bool Block;
    public int Answers;
    public async Task<Proposal> ProposeAsync(ProposalInput input, CancellationToken token)
    {
        Started.TrySetResult();
        if (Block) await Release.Task.WaitAsync(token);
        return Propose is null ? await new DemoAiProvider().ProposeAsync(input, token) : await Propose(input, token);
    }
    public Task<Answer> AnswerAsync(AnswerInput input, CancellationToken token)
    {
        Interlocked.Increment(ref Answers);
        return Answer is null ? new DemoAiProvider().AnswerAsync(input, token) : Answer(input, token);
    }
}

public class AdvancedTests : IClassFixture<TestApp>
{
    private readonly TestApp app;
    public AdvancedTests(TestApp app) => this.app = app;
    private async Task WithDb(Func<BoardDb, Task> action)
    {
        using var scope = app.Services.CreateScope();
        await action(scope.ServiceProvider.GetRequiredService<BoardDb>());
    }
    [Fact]
    public async Task ApprovalClaimIgnored_NoWrites()
    {
        using var client = await app.Login();
        var (item, run) = await Propose(client);
        var before = (await Json(await client.GetAsync("/api/projects/1/knowledge"))).ToJsonString();
        await WithDb(db => db.Database.ExecuteSqlRawAsync("CREATE TRIGGER ignore_approval BEFORE UPDATE ON AiRuns WHEN NEW.Status = 'Approved' BEGIN SELECT RAISE(IGNORE); END"));
        try
        {
            await Error(await client.PostAsJsonAsync($"/api/projects/1/runs/{Id(run)}/approve", Approval(item, run)), 409, "already_decided");
            Assert.Equal(before, (await Json(await client.GetAsync("/api/projects/1/knowledge"))).ToJsonString());
            Assert.Equal("AwaitingApproval", (await Wait(client, Id(run)))["status"]!.ToString());
            var detail = await Json(await client.GetAsync($"/api/projects/1/work-items/{Id(item)}"));
            Assert.Empty(detail["children"]!.AsArray());
            Assert.Equal(Id(item, "version"), Id(detail, "version"));
        }
        finally { await WithDb(db => db.Database.ExecuteSqlRawAsync("DROP TRIGGER ignore_approval")); }
    }
    [Fact]
    public async Task TaskInsertFailure_EntireApprovalRollsBack()
    {
        using var client = await app.Login();
        var (item, run) = await Propose(client, "付款改變銀行轉帳", "付款僅支援銀行轉帳，暫不接信用卡。");
        var before = (await Json(await client.GetAsync("/api/projects/1/knowledge"))).ToJsonString();
        await WithDb(db => db.Database.ExecuteSqlRawAsync("CREATE TRIGGER reject_tasks BEFORE INSERT ON WorkItems WHEN NEW.Kind = 'Task' BEGIN SELECT RAISE(ABORT, 'test_failure'); END"));
        try
        {
            await Error(await client.PostAsJsonAsync($"/api/projects/1/runs/{Id(run)}/approve", new {
                version = Id(item, "version"), resolutions = run["proposal"]!["conflicts"]!.AsArray().Select(c => new { knowledgeId = Id(c!, "knowledgeId"), action = "supersede" }) }), 500, "internal_error");
            Assert.Equal("AwaitingApproval", (await Wait(client, Id(run)))["status"]!.ToString());
            Assert.Equal(before, (await Json(await client.GetAsync("/api/projects/1/knowledge"))).ToJsonString());
            var detail = await Json(await client.GetAsync($"/api/projects/1/work-items/{Id(item)}"));
            Assert.Empty(detail["children"]!.AsArray());
            Assert.Equal(Id(item, "version"), Id(detail, "version"));
        }
        finally { await WithDb(db => db.Database.ExecuteSqlRawAsync("DROP TRIGGER reject_tasks")); }
    }
    [Fact]
    public async Task ConflictAlreadySuperseded_StaleAndNoWrites()
    {
        using var client = await app.Login();
        var (item, run) = await Propose(client, "付款銀行轉帳變更", "付款僅支援銀行轉帳，暫不接信用卡。");
        Assert.Contains(run["proposal"]!["conflicts"]!.AsArray(), c => Id(c!, "knowledgeId") == 2);
        await WithDb(db => db.KnowledgeEntries.Where(k => k.Id == 2).ExecuteUpdateAsync(s => s.SetProperty(k => k.SupersededById, 3)));
        try
        {
            var before = (await Json(await client.GetAsync("/api/projects/1/knowledge"))).ToJsonString();
            await Error(await client.PostAsJsonAsync($"/api/projects/1/runs/{Id(run)}/approve", new {
                version = Id(item, "version"), resolutions = run["proposal"]!["conflicts"]!.AsArray().Select(c => new { knowledgeId = Id(c!, "knowledgeId"), action = "supersede" }) }), 409, "stale_proposal");
            Assert.Equal(before, (await Json(await client.GetAsync("/api/projects/1/knowledge"))).ToJsonString());
            Assert.Equal("AwaitingApproval", (await Wait(client, Id(run)))["status"]!.ToString());
        }
        finally { await WithDb(db => db.KnowledgeEntries.Where(k => k.Id == 2).ExecuteUpdateAsync(s => s.SetProperty(k => k.SupersededById, (int?)null))); }
    }
    [Fact]
    public async Task EditThenRetry_NewContentCanRun()
    {
        using var client = await app.Login();
        var (item, run) = await Propose(client);
        item = await Json(await client.PatchAsJsonAsync($"/api/projects/1/work-items/{Id(item)}", new { version = Id(item, "version"), title = "新付款需求", description = "付款支援轉帳" }));
        var retry = await Json(await client.PostAsJsonAsync($"/api/projects/1/work-items/{Id(item)}/runs", new { }));
        retry = await Wait(client, Id(retry));
        Assert.Equal(Id(item, "contentVersion"), Id(retry, "contentVersion"));
        Assert.Equal("新付款需求", retry["proposal"]!["decision"]!["title"]!.ToString());
        Assert.Equal("Stale", (await Wait(client, Id(run), "Stale"))["status"]!.ToString());
    }
    [Fact]
    public async Task WrongVersion_ApproveAndRejectRollback()
    {
        using var client = await app.Login();
        var (item, run) = await Propose(client);
        await Error(await client.PostAsJsonAsync($"/api/projects/1/runs/{Id(run)}/approve", new { version = 9999, resolutions = Array.Empty<object>() }), 409, "version_conflict");
        await Error(await client.PostAsJsonAsync($"/api/projects/1/runs/{Id(run)}/reject", new { version = 9999, note = "退回" }), 409, "version_conflict");
        Assert.Equal("AwaitingApproval", (await Wait(client, Id(run)))["status"]!.ToString());
        var detail = await Json(await client.GetAsync($"/api/projects/1/work-items/{Id(item)}"));
        Assert.Empty(detail["children"]!.AsArray());
        Assert.Equal(Id(item, "version"), Id(detail, "version"));
    }
    [Fact]
    public async Task ForeignIds_SameProjectPathAlways404()
    {
        using var client = await app.Login();
        using var other = await app.Login("ming");
        var item = await Json(await other.PostAsJsonAsync("/api/projects/2/work-items", new { kind = "Story", title = "專案乙", description = "請假流程" }));
        var board = await Json(await other.GetAsync("/api/projects/2/board"));
        item = await Json(await other.PostAsJsonAsync($"/api/projects/2/work-items/{Id(item)}/move", new { version = Id(item, "version"), toStageId = Stage(board, "Story", 1) }));
        var detail = await Json(await other.GetAsync($"/api/projects/2/work-items/{Id(item)}"));
        var runId = Id(detail["runs"]![0]!);
        await Error(await client.GetAsync($"/api/projects/1/work-items/{Id(item)}"), 404, "not_found");
        await Error(await client.GetAsync($"/api/projects/1/runs/{runId}"), 404, "not_found");
        await Error(await client.PatchAsJsonAsync($"/api/projects/1/work-items/{Id(item)}", new { version = Id(item, "version"), title = "修改", description = "" }), 404, "not_found");
        await Error(await client.PostAsJsonAsync($"/api/projects/1/work-items/{Id(item)}/move", new { version = Id(item, "version"), toStageId = 1 }), 404, "not_found");
        await Error(await client.PostAsJsonAsync($"/api/projects/1/runs/{runId}/approve", new { version = 1, resolutions = Array.Empty<object>() }), 404, "not_found");
        await Error(await client.PostAsJsonAsync($"/api/projects/1/runs/{runId}/reject", new { version = 1, note = "退回" }), 404, "not_found");
    }
    [Fact]
    public async Task Retrieval_TwoCharacterTermsFindEntries()
    {
        using var client = await app.Login();
        await WithDb(async db => {
            var retrieval = new Retrieval(db);
            Assert.Contains(await retrieval.Search(1, TextGrams.Question("匯出")), k => k.Id == 1);
            Assert.Contains(await retrieval.Search(1, TextGrams.Question("付款")), k => k.Id == 2);
            Assert.Empty(await retrieval.Search(2, TextGrams.Question("付款")));
        });
    }
    [Fact]
    public async Task Retrieval_ProjectFilterBeforeTopSix()
    {
        using var client = await app.Login();
        await WithDb(async db => {
            var retrieval = new Retrieval(db);
            var entries = new List<KnowledgeEntry>();
            try
            {
                for (var i = 0; i < 6; i++)
                {
                    var entry = new KnowledgeEntry { ProjectId = 2, Title = "付款", Body = "付款", DecidedById = 4 };
                    entries.Add(entry);
                    db.KnowledgeEntries.Add(entry);
                    await db.SaveChangesAsync();
                    await retrieval.Index(entry);
                }
                Assert.Contains(await retrieval.Search(1, TextGrams.Split("付款")), k => k.Id == 2);
            }
            finally
            {
                foreach (var entry in entries) await db.Database.ExecuteSqlInterpolatedAsync($"DELETE FROM knowledge_fts WHERE rowid = {entry.Id}");
                db.KnowledgeEntries.RemoveRange(entries);
                await db.SaveChangesAsync();
            }
        });
    }
    [Fact]
    public async Task TrackedVersion_SecondWriterRejected()
    {
        using var client = await app.Login();
        var item = await Create(client);
        using var firstScope = app.Services.CreateScope();
        using var secondScope = app.Services.CreateScope();
        var first = firstScope.ServiceProvider.GetRequiredService<BoardDb>();
        var second = secondScope.ServiceProvider.GetRequiredService<BoardDb>();
        var a = await first.WorkItems.SingleAsync(w => w.Id == Id(item));
        var b = await second.WorkItems.SingleAsync(w => w.Id == Id(item));
        a.Title = "第一個寫入"; a.Version++;
        b.Title = "第二個寫入"; b.Version++;
        await first.SaveChangesAsync();
        await Assert.ThrowsAsync<DbUpdateConcurrencyException>(() => second.SaveChangesAsync());
        Assert.Equal("第一個寫入", (await Json(await client.GetAsync($"/api/projects/1/work-items/{Id(item)}")))["title"]!.ToString());
    }
    [Fact]
    public async Task MoveInsertRunFailure_NoCardChanges()
    {
        using var client = await app.Login();
        var item = await Create(client);
        await WithDb(db => db.Database.ExecuteSqlRawAsync("CREATE TRIGGER reject_runs BEFORE INSERT ON AiRuns BEGIN SELECT RAISE(ABORT, 'test_failure'); END"));
        try
        {
            await Error(await client.PostAsJsonAsync($"/api/projects/1/work-items/{Id(item)}/move", new { version = Id(item, "version"), toStageId = Stage(await Board(client), "Story", 1) }), 500, "internal_error");
            var detail = await Json(await client.GetAsync($"/api/projects/1/work-items/{Id(item)}"));
            Assert.Equal(Id(item, "version"), Id(detail, "version"));
            Assert.Equal(Id(item, "stageId"), Id(detail, "stageId"));
            Assert.Empty(detail["runs"]!.AsArray());
        }
        finally { await WithDb(db => db.Database.ExecuteSqlRawAsync("DROP TRIGGER reject_runs")); }
    }
    [Fact]
    public async Task MoveFailure_StaleUpdateRollsBack()
    {
        using var client = await app.Login();
        var (item, run) = await Propose(client);
        await WithDb(db => db.Database.ExecuteSqlRawAsync("CREATE TRIGGER reject_move BEFORE UPDATE ON WorkItems WHEN NEW.StageId <> OLD.StageId BEGIN SELECT RAISE(ABORT, 'test_failure'); END"));
        try
        {
            await Error(await client.PostAsJsonAsync($"/api/projects/1/work-items/{Id(item)}/move", new { version = Id(item, "version"), toStageId = Stage(await Board(client), "Story", 0) }), 500, "internal_error");
            Assert.Equal("AwaitingApproval", (await Wait(client, Id(run)))["status"]!.ToString());
            var detail = await Json(await client.GetAsync($"/api/projects/1/work-items/{Id(item)}"));
            Assert.Equal(Id(item, "version"), Id(detail, "version"));
            Assert.Equal(Id(item, "stageId"), Id(detail, "stageId"));
        }
        finally { await WithDb(db => db.Database.ExecuteSqlRawAsync("DROP TRIGGER reject_move")); }
    }
    [Fact]
    public async Task ActiveRunUniqueIndex_RejectsDuplicate()
    {
        using var client = await app.Login();
        var (item, _) = await Propose(client);
        await WithDb(async db => {
            db.AiRuns.Add(new() { ProjectId = 1, WorkItemId = Id(item), StageId = Id(item, "stageId"), AgentId = 1 });
            await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());
        });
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

public class AiTests
{
    [Theory]
    [InlineData("foreign")]
    [InlineData("fakeQuote")]
    [InlineData("noTasks")]
    [InlineData("tooLong")]
    [InlineData("failure")]
    [InlineData("timeout")]
    public async Task UntrustedProposal_FilterOrFail(string mode)
    {
        var ai = new ControlledAi();
        ai.Propose = async (input, token) => {
            if (mode == "failure") throw new InvalidOperationException("private_details");
            if (mode == "timeout") throw new OperationCanceledException();
            var p = await new DemoAiProvider().ProposeAsync(input, token);
            return mode switch {
                "foreign" => p with { Conflicts = [new(9999, input.Knowledge[0].Body, "說明")] },
                "fakeQuote" => p with { Conflicts = [new(2, "捏造的內容", "說明")] },
                "tooLong" => p with { Summary = new string('字', 1001) }, _ => p };
        };
        using var app = new TestApp { Provider = ai };
        using var client = await app.Login();
        if (mode == "noTasks")
        {
            using var scope = app.Services.CreateScope();
            await scope.ServiceProvider.GetRequiredService<BoardDb>().Agents.Where(a => a.ProjectId == 1).ExecuteUpdateAsync(s => s.SetProperty(a => a.AllowCreateTasks, false));
        }
        var item = await Move(client, await Create(client, "付款銀行轉帳", "付款僅支援銀行轉帳，暫不接信用卡。"), Stage(await Board(client), "Story", 1));
        var detail = await Json(await client.GetAsync($"/api/projects/1/work-items/{Id(item)}"));
        var failed = mode is "tooLong" or "failure" or "timeout";
        var run = await Wait(client, Id(detail["runs"]![0]!), failed ? "Failed" : "AwaitingApproval");
        if (failed)
        {
            Assert.Equal(mode == "tooLong" ? "ai_invalid_output" : mode == "timeout" ? "ai_timeout" : "ai_failed", run["errorCode"]!.ToString());
            Assert.Null(run["proposal"]);
            Assert.DoesNotContain("private_details", run.ToJsonString());
        }
        else if (mode == "noTasks")
        {
            Assert.Empty(run["proposal"]!["tasks"]!.AsArray());
            await Json(await client.PostAsJsonAsync($"/api/projects/1/runs/{Id(run)}/approve", Approval(item, run)));
            Assert.Empty((await Json(await client.GetAsync($"/api/projects/1/work-items/{Id(item)}")))["children"]!.AsArray());
        }
        else Assert.Empty(run["proposal"]!["conflicts"]!.AsArray());
    }
    [Theory]
    [InlineData("foreign")]
    [InlineData("fakeQuote")]
    [InlineData("tooLong")]
    public async Task UntrustedAnswer_NoInventedSources(string mode)
    {
        var ai = new ControlledAi { Answer = (input, _) => Task.FromResult(new Answer(true, mode == "tooLong" ? new string('字', 2001) : "有答案", [new(mode == "foreign" ? 99999 : 2, mode == "foreign" ? input.Knowledge[0].Body : "捏造的原文")])) };
        using var app = new TestApp { Provider = ai };
        using var client = await app.Login();
        var response = await client.PostAsJsonAsync("/api/projects/1/ask", new { question = "付款銀行轉帳" });
        if (mode == "tooLong") await Error(response, 502, "ai_invalid_output");
        else
        {
            var answer = await Json(response);
            Assert.False(answer["answered"]!.GetValue<bool>());
            Assert.Equal("查不到", answer["answer"]!.ToString());
            Assert.Empty(answer["citations"]!.AsArray());
        }
    }
    [Fact]
    public async Task OnlyQuestionParticles_DoesNotCallAi()
    {
        var ai = new ControlledAi();
        using var app = new TestApp { Provider = ai };
        using var client = await app.Login();
        using (var scope = app.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<BoardDb>();
            var entry = new KnowledgeEntry { ProjectId = 1, Title = "請問是否可以嗎", Body = "請問是否可以嗎", DecidedById = 1 };
            db.KnowledgeEntries.Add(entry);
            await db.SaveChangesAsync();
            await new Retrieval(db).Index(entry);
        }
        var answer = await Json(await client.PostAsJsonAsync("/api/projects/1/ask", new { question = "請問是否可以嗎" }));
        Assert.False(answer["answered"]!.GetValue<bool>());
        Assert.Equal(0, ai.Answers);
    }
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task RunningProposalChanged_LateResultDiscarded(bool edit)
    {
        var ai = new ControlledAi { Block = true };
        using var app = new TestApp { Provider = ai };
        using var client = await app.Login();
        var board = await Board(client);
        var item = await Move(client, await Create(client), Stage(board, "Story", 1));
        await ai.Started.Task.WaitAsync(TimeSpan.FromSeconds(10));
        var detail = await Json(await client.GetAsync($"/api/projects/1/work-items/{Id(item)}"));
        var runId = Id(detail["runs"]![0]!);
        Assert.Equal("Running", detail["runs"]![0]!["status"]!.ToString());
        if (edit) await Json(await client.PatchAsJsonAsync($"/api/projects/1/work-items/{Id(item)}", new { version = Id(item, "version"), title = "內容變更", description = "變更後" }));
        else await Move(client, item, Stage(board, "Story", 0));
        ai.Release.TrySetResult();
        await Wait(client, runId, "Stale");
        // 第二件工作結束表示單一讀取者已經處理完第一件的晚到結果。
        await Propose(client, "付款銀行轉帳", "付款支援銀行轉帳");
        var stale = await Wait(client, runId, "Stale");
        Assert.Null(stale["proposal"]);
        await Error(await client.PostAsJsonAsync($"/api/projects/1/runs/{runId}/approve", new { version = Id(item, "version"), resolutions = Array.Empty<object>() }), 409, "stale_proposal");
    }
    [Fact]
    public async Task Restart_RunningRunRecovered()
    {
        var ai = new ControlledAi { Block = true };
        var first = new TestApp { Provider = ai, DeleteDatabase = false };
        var path = first.DatabasePath;
        int runId;
        using (var client = await first.Login())
        {
            var item = await Move(client, await Create(client), Stage(await Board(client), "Story", 1));
            await ai.Started.Task.WaitAsync(TimeSpan.FromSeconds(10));
            var detail = await Json(await client.GetAsync($"/api/projects/1/work-items/{Id(item)}"));
            runId = Id(detail["runs"]![0]!);
            Assert.Equal("Running", detail["runs"]![0]!["status"]!.ToString());
        }
        first.Dispose();
        using var second = new TestApp { DatabasePath = path };
        using var newClient = second.CreateClient(new() { AllowAutoRedirect = false });
        await Json(await newClient.PostAsJsonAsync("/api/auth/login", new { userName = "an", password = first.Password }));
        await Wait(newClient, runId);
    }
}

public class ValidatorTests
{
    [Fact]
    public void TextGrams_CjkAndAlphanumeric()
    {
        Assert.Equal(new[] { "付款", "款匯", "匯出", "a12", "單" }, TextGrams.Split("付款匯出 A12 A12，單"));
        Assert.Equal(new[] { "𠀀𠀁" }, TextGrams.Split("𠀀𠀁"));
        Assert.Empty(TextGrams.Question("為什麼請問是否可以嗎呢"));
    }
    [Theory]
    [InlineData("summary")]
    [InlineData("title")]
    [InlineData("body")]
    [InlineData("tasks")]
    [InlineData("conflicts")]
    [InlineData("questions")]
    [InlineData("taskTitle")]
    [InlineData("taskDescription")]
    [InlineData("question")]
    public void ProposalLimit_RejectsOversizedField(string field)
    {
        var p = new Proposal("摘要", new("標題", "內文"), [], [], []);
        p = field switch {
            "summary" => p with { Summary = new string('字', 1001) },
            "title" => p with { Decision = new(new string('字', 201), "內文") },
            "body" => p with { Decision = new("標題", new string('字', 4001)) },
            "tasks" => p with { Tasks = Enumerable.Repeat(new TaskDraft("工作", ""), 11).ToList() },
            "conflicts" => p with { Conflicts = Enumerable.Repeat(new Conflict(1, "原文", "說明"), 11).ToList() },
            "questions" => p with { Questions = Enumerable.Repeat("問題", 11).ToList() },
            "taskTitle" => p with { Tasks = [new(new string('字', 201), "")] },
            "taskDescription" => p with { Tasks = [new("工作", new string('字', 8001))] },
            _ => p with { Questions = [new string('字', 501)] } };
        Assert.Equal("ai_invalid_output", Assert.Throws<DomainException>(() => ProposalValidator.Validate(p, [], true)).Code);
    }
    [Fact]
    public void ValidQuote_IgnoresWhitespaceAndOnlyAcceptsSuppliedIds()
    {
        var entries = new[] { new KnowledgeEntry { Id = 1, Title = "標題", Body = "銀行 轉帳" } };
        var p = new Proposal("摘要", new("標題", "內文"), [], [new(1, "銀行\n轉帳", "說明"), new(2, "銀行轉帳", "說明"), new(1, "其他內容", "說明")], []);
        Assert.Single(ProposalValidator.Validate(p, entries, true).Conflicts);
        Assert.True(AnswerValidator.Validate(new(true, "答案", [new(1, "銀行轉帳")]), entries).Answered);
        Assert.Equal("ai_invalid_output", Assert.Throws<DomainException>(() => AnswerValidator.Validate(new(true, "答案", Enumerable.Repeat(new Citation(1, "標題"), 11).ToList()), entries)).Code);
    }
}

using System.Text.Json;
using DecisionBoard.Api.Application;
using DecisionBoard.Api.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace DecisionBoard.Api.Infrastructure;

// 逐件執行 AI 分析，將失敗限制在單一工作，並丟棄已過期的晚到結果。
public class AiRunWorker(IServiceScopeFactory scopes, RunQueue queue, ILogger<AiRunWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await RecoverQueuedRunsAsync(stoppingToken);
        try
        {
            await foreach (var runId in queue.Channel.Reader.ReadAllAsync(stoppingToken))
                await ProcessSafelyAsync(runId, stoppingToken);
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
        }
    }

    private async Task RecoverQueuedRunsAsync(CancellationToken stoppingToken)
    {
        using var scope = scopes.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<BoardDb>();
        await db.AiRuns
            .Where(run => run.Status == RunStatus.Running)
            .ExecuteUpdateAsync(update => update.SetProperty(run => run.Status, RunStatus.Queued), stoppingToken);
        var runIds = await db.AiRuns
            .Where(run => run.Status == RunStatus.Queued)
            .Select(run => run.Id)
            .ToListAsync(stoppingToken);
        foreach (var runId in runIds) queue.Notify(runId);
    }

    private async Task ProcessSafelyAsync(int runId, CancellationToken stoppingToken)
    {
        try
        {
            await ProcessAsync(runId, stoppingToken);
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
        }
        catch (Exception exception)
        {
            LogFailure(runId, ErrorCodes.AiFailed, exception);
            await MarkFailedSafelyAsync(runId, stoppingToken);
        }
    }

    private async Task MarkFailedSafelyAsync(int runId, CancellationToken stoppingToken)
    {
        try
        {
            using var scope = scopes.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<BoardDb>();
            await db.AiRuns
                .Where(run => run.Id == runId &&
                    (run.Status == RunStatus.Queued || run.Status == RunStatus.Running))
                .ExecuteUpdateAsync(update => update
                    .SetProperty(run => run.Status, RunStatus.Failed)
                    .SetProperty(run => run.ErrorCode, ErrorCodes.AiFailed), stoppingToken);
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
        }
        catch (Exception exception)
        {
            LogFailure(runId, ErrorCodes.AiFailed, exception);
        }
    }

    private void LogFailure(int runId, string code, Exception exception) =>
        logger.LogWarning("工作 {RunId}，錯誤代碼 {ErrorCode}，例外型別 {ExceptionType}",
            runId, code, exception.GetType().Name);

    private async Task ProcessAsync(int runId, CancellationToken stoppingToken)
    {
        using var scope = scopes.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<BoardDb>();
        var claimed = await db.AiRuns
            .Where(run => run.Id == runId && run.Status == RunStatus.Queued)
            .ExecuteUpdateAsync(update => update.SetProperty(run => run.Status, RunStatus.Running), stoppingToken);
        if (claimed != 1) return;
        var run = await db.AiRuns.AsNoTracking().SingleAsync(run => run.Id == runId, stoppingToken);
        var result = await GenerateAsync(scope.ServiceProvider, db, run, stoppingToken);
        if (stoppingToken.IsCancellationRequested) return;
        if (result.Review is not null)
        {
            await scope.ServiceProvider.GetRequiredService<ReviewService>()
                .CompleteAsync(run, result.Review, result.Provider, result.Model);
            return;
        }
        // BR-05：只更新仍在執行的工作，卡片改動後的晚到結果不能復活。
        await db.AiRuns
            .Where(run => run.Id == runId && run.Status == RunStatus.Running)
            .ExecuteUpdateAsync(update => update
                .SetProperty(run => run.Status, result.ErrorCode == null
                    ? RunStatus.AwaitingApproval : RunStatus.Failed)
                .SetProperty(run => run.ProposalJson, result.Json)
                .SetProperty(run => run.ErrorCode, result.ErrorCode)
                .SetProperty(run => run.Provider, result.Provider)
                .SetProperty(run => run.Model, result.Model), stoppingToken);
    }

    private async Task<RunResult> GenerateAsync(
        IServiceProvider services, BoardDb db, AiRun run, CancellationToken stoppingToken)
    {
        IAiProvider? provider = null;
        try
        {
            provider = await services.GetRequiredService<AiProviderResolver>().ResolveAsync(run.ProjectId);
            var (json, review) = await RunAgentAsync(services, db, provider, run, stoppingToken);
            return new(json, null, provider.Name, provider.Model, review);
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            return new(null, null, provider?.Name ?? "anthropic", provider?.Model);
        }
        catch (Exception exception)
        {
            var code = exception switch
            {
                OperationCanceledException => ErrorCodes.AiTimeout,
                DomainException domain => domain.Code,
                _ => ErrorCodes.AiFailed
            };
            LogFailure(run.Id, code, exception);
            return new(null, code, provider?.Name ?? "anthropic", provider?.Model);
        }
    }

    private static async Task<(string? Json, ReviewReport? Review)> RunAgentAsync(
        IServiceProvider services, BoardDb db, IAiProvider provider, AiRun run, CancellationToken stoppingToken)
    {
        var item = await db.WorkItems
            .AsNoTracking()
            .SingleAsync(item => item.ProjectId == run.ProjectId && item.Id == run.WorkItemId, stoppingToken);
        var agent = await db.Agents
            .Include(agent => agent.Skills)
            .AsNoTracking()
            .SingleAsync(agent => agent.ProjectId == run.ProjectId && agent.Id == run.AgentId, stoppingToken);
        var parentTitle = await db.WorkItems
            .Where(parent => parent.Id == item.ParentId)
            .Select(parent => parent.Title)
            .SingleOrDefaultAsync(stoppingToken);
        var knowledge = await services.GetRequiredService<Retrieval>()
            .SearchAsync(run.ProjectId, TextGrams.Split($"{item.Title} {item.Description} {parentTitle} {run.Note}"));
        // BR-17：示範與真 AI 共用送出前檢查，卡片、指示與檢索內容都逐段檢查。
        SecretScanner.EnsureSafe(new[] { item.Title, item.Description, parentTitle, run.Note, agent.Instructions }
            .Concat(agent.Skills.Select(skill => skill.Instructions))
            .Concat(knowledge.SelectMany(entry => new[] { entry.Title, entry.Body, entry.RelatedQuestion })));
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(stoppingToken);
        var options = services.GetRequiredService<IOptions<AiOptions>>().Value;
        timeout.CancelAfter(TimeSpan.FromSeconds(options.TimeoutSeconds));
        if (agent.Mode == AgentMode.Review)
        {
            var review = await provider
                .ReviewAsync(new(item, parentTitle, run.Note ?? "", agent, knowledge), timeout.Token)
                .WaitAsync(timeout.Token);
            return (null, ProposalValidator.Validate(review, knowledge));
        }
        var proposal = await provider.ProposeAsync(new(item, agent, knowledge), timeout.Token).WaitAsync(timeout.Token);
        var validated = ProposalValidator.Validate(proposal, knowledge,
            agent.AllowCreateTasks && run.SplitTasks);
        return (JsonSerializer.Serialize(validated, ApiJson.Json), null);
    }

    private record RunResult(string? Json, string? ErrorCode, string Provider, string? Model,
        ReviewReport? Review = null);
}

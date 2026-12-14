using System.Text.Json;
using System.Threading.Channels;
using DecisionBoard.Api.Application;
using DecisionBoard.Api.Domain;
using Microsoft.EntityFrameworkCore;

namespace DecisionBoard.Api.Infrastructure;

public class RunQueue
{
    public Channel<int> Channel { get; } = System.Threading.Channels.Channel.CreateUnbounded<int>(new() { SingleReader = true });
    public void Notify(int id) => Channel.Writer.TryWrite(id);
}
public class AiRunWorker(IServiceScopeFactory scopes, RunQueue queue) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using (var scope = scopes.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<BoardDb>();
            await db.AiRuns.Where(r => r.Status == RunStatus.Running).ExecuteUpdateAsync(s => s.SetProperty(r => r.Status, RunStatus.Queued), stoppingToken);
            foreach (var id in await db.AiRuns.Where(r => r.Status == RunStatus.Queued).Select(r => r.Id).ToListAsync(stoppingToken)) queue.Notify(id);
        }
        try { await foreach (var id in queue.Channel.Reader.ReadAllAsync(stoppingToken)) await Process(id, stoppingToken); }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { }
    }
    private async Task Process(int id, CancellationToken stoppingToken)
    {
        using var scope = scopes.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<BoardDb>();
        if (await db.AiRuns.Where(r => r.Id == id && r.Status == RunStatus.Queued).ExecuteUpdateAsync(s => s.SetProperty(r => r.Status, RunStatus.Running), stoppingToken) != 1) return;
        var run = await db.AiRuns.AsNoTracking().SingleAsync(r => r.Id == id, stoppingToken);
        string? error = null;
        string? json = null;
        var provider = scope.ServiceProvider.GetRequiredService<IAiProvider>();
        try
        {
            var item = await db.WorkItems.AsNoTracking().SingleAsync(w => w.ProjectId == run.ProjectId && w.Id == run.WorkItemId, stoppingToken);
            var agent = await db.Agents.Include(a => a.Skills).AsNoTracking().SingleAsync(a => a.ProjectId == run.ProjectId && a.Id == run.AgentId, stoppingToken);
            var knowledge = await scope.ServiceProvider.GetRequiredService<Retrieval>().Search(run.ProjectId, TextGrams.Split(item.Title + " " + item.Description));
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(stoppingToken);
            timeout.CancelAfter(TimeSpan.FromSeconds(60));
            var proposal = await provider.ProposeAsync(new(item, agent, knowledge), timeout.Token).WaitAsync(timeout.Token);
            json = JsonSerializer.Serialize(ProposalValidator.Validate(proposal, knowledge, agent.AllowCreateTasks), BoardService.Json);
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { return; }
        catch (OperationCanceledException) { error = "ai_timeout"; }
        catch (DomainException e) when (e.Code == "ai_invalid_output") { error = "ai_invalid_output"; }
        catch (Exception) { error = "ai_failed"; }
        await db.AiRuns.Where(r => r.Id == id && r.Status == RunStatus.Running).ExecuteUpdateAsync(s =>
            s.SetProperty(r => r.Status, error == null ? RunStatus.AwaitingApproval : RunStatus.Failed).SetProperty(r => r.ProposalJson, json)
                .SetProperty(r => r.ErrorCode, error).SetProperty(r => r.Provider, provider.Name), stoppingToken);
    }
}

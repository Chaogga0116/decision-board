using System.Text.Json;
using DecisionBoard.Api.Controllers.Contracts;
using DecisionBoard.Api.Domain;
using DecisionBoard.Api.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace DecisionBoard.Api.Application;

// 負責同意與退回建議；同意產生的卡片、決定與取代關係必須一起提交。
public class ApprovalService(
    BoardDb db, Retrieval retrieval, WorkItemService workItems, AiRunService runs,
    RunQueue queue, ILogger<ApprovalService> logger)
{
    public Task<WorkItem> ApproveAsync(
        int projectId, int runId, int userId, int version, List<Resolution> resolutions) =>
        DecideAsync(projectId, runId, userId, version, resolutions, null, true);

    public Task<WorkItem> RejectAsync(int projectId, int runId, int userId, int version, string note) =>
        DecideAsync(projectId, runId, userId, version, null, note, false);

    private async Task<WorkItem> DecideAsync(
        int projectId, int runId, int userId, int version,
        List<Resolution>? resolutions, string? note, bool approve)
    {
        if (!approve) WorkflowRules.ValidateText(note, 500, true);
        // BR-08：同意造成的所有寫入都在同一交易，任何失敗都回復。
        await using var transaction = await db.Database.BeginTransactionAsync();
        var run = await ClaimDecisionAsync(projectId, runId, userId, note, approve);
        var item = await workItems.GetWorkItemAsync(projectId, run.WorkItemId);
        if (item.StageId != run.StageId || item.ContentVersion != run.ContentVersion)
            throw WorkflowRules.WorkflowError(ErrorCodes.StaleProposal);
        WorkflowRules.CheckVersion(item, version);
        var queued = approve ? await ApplyApprovalAsync(projectId, userId, item, run, resolutions) : [];
        item.Version++;
        item.UpdatedAt = DateTime.UtcNow;
        await db.SaveChangesAsync();
        await transaction.CommitAsync();
        foreach (var pending in queued) queue.Notify(pending.Id);
        var supersededIds = resolutions?
            .Where(resolution => resolution.Action == "supersede")
            .Select(resolution => resolution.KnowledgeId) ?? [];
        logger.LogInformation("{Action}工作 {RunId}，決定人 {UserId}，取代決定 {SupersededIds}",
            approve ? "同意" : "退回", runId, userId, string.Join(',', supersededIds));
        return item;
    }

    private async Task<AiRun> ClaimDecisionAsync(
        int projectId, int runId, int userId, string? note, bool approve)
    {
        // BR-07：以條件更新搶先取得決定權，避免重複建立卡片與決定。
        var count = await db.AiRuns
            .Where(run => run.ProjectId == projectId && run.Id == runId && run.Status == RunStatus.AwaitingApproval)
            .ExecuteUpdateAsync(update => update
                .SetProperty(run => run.Status, approve ? RunStatus.Approved : RunStatus.Rejected)
                .SetProperty(run => run.DecidedById, userId)
                .SetProperty(run => run.DecidedAt, DateTime.UtcNow)
                .SetProperty(run => run.RejectionNote, note));
        var run = await runs.GetRunAsync(projectId, runId);
        if (count == 0)
            throw WorkflowRules.WorkflowError(
                run.Status == RunStatus.Stale ? ErrorCodes.StaleProposal : ErrorCodes.AlreadyDecided);
        return run;
    }

    private async Task<List<AiRun>> ApplyApprovalAsync(
        int projectId, int userId, WorkItem item, AiRun run, List<Resolution>? resolutions)
    {
        var proposal = JsonSerializer.Deserialize<Proposal>(run.ProposalJson!, ApiJson.Json)!;
        ValidateResolutions(proposal, resolutions);
        var entry = new KnowledgeEntry
        {
            ProjectId = projectId,
            Title = proposal.Decision.Title,
            Body = proposal.Decision.Body,
            SourceWorkItemId = item.Id,
            DecidedById = userId
        };
        db.KnowledgeEntries.Add(entry);
        await db.SaveChangesAsync();
        foreach (var resolution in resolutions!.Where(resolution => resolution.Action == "supersede"))
        {
            var updated = await db.KnowledgeEntries
                .Where(entry => entry.ProjectId == projectId && entry.Id == resolution.KnowledgeId &&
                    entry.SupersededById == null)
                .ExecuteUpdateAsync(update => update.SetProperty(entry => entry.SupersededById, entry.Id));
            if (updated != 1) throw WorkflowRules.WorkflowError(ErrorCodes.StaleProposal);
        }
        var queued = await CreateTasksAsync(projectId, userId, item, run, proposal);
        await retrieval.IndexAsync(entry);
        return queued;
    }

    private static void ValidateResolutions(Proposal proposal, List<Resolution>? resolutions)
    {
        // BR-06：必須逐一裁決衝突，不能默認取代或接受額外決定編號。
        var conflicts = proposal.Conflicts.Select(conflict => conflict.KnowledgeId).ToArray();
        var missing = conflicts
            .Where(knowledgeId => resolutions?.Count(resolution => resolution is not null &&
                resolution.KnowledgeId == knowledgeId && resolution.Action is "supersede" or "keep") != 1)
            .ToArray();
        if (missing.Length > 0 || resolutions is null || resolutions.Count != conflicts.Length ||
            resolutions.Any(resolution => resolution is null || !conflicts.Contains(resolution.KnowledgeId)))
            throw WorkflowRules.WorkflowError(ErrorCodes.ConflictUnresolved, new { missing });
    }

    private async Task<List<AiRun>> CreateTasksAsync(
        int projectId, int userId, WorkItem item, AiRun run, Proposal proposal)
    {
        // BR-09：以同意當下的權限為準，避免沿用已撤銷的建議權限。
        var agent = await db.Agents.SingleAsync(agent => agent.ProjectId == projectId && agent.Id == run.AgentId);
        if (!agent.AllowCreateTasks || proposal.Tasks.Count == 0) return [];
        var start = await db.Stages
            .SingleAsync(stage => stage.ProjectId == projectId && stage.Kind == ItemKind.Task && stage.IsInitial);
        var number = await workItems.NextWorkItemNumberAsync(projectId);
        var items = new List<WorkItem>();
        foreach (var task in proposal.Tasks)
        {
            var child = new WorkItem
            {
                ProjectId = projectId,
                Number = number++,
                Kind = ItemKind.Task,
                ParentId = item.Id,
                StageId = start.Id,
                Title = task.Title,
                Description = task.Description,
                CreatedById = userId
            };
            db.WorkItems.Add(child);
            items.Add(child);
        }
        await db.SaveChangesAsync();
        var queued = new List<AiRun>();
        if (start.AgentId.HasValue)
            foreach (var child in items) queued.Add(await runs.EnqueueAsync(child, start));
        return queued;
    }
}

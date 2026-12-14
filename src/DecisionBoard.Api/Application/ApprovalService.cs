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
        int projectId, int runId, int userId, int version, List<Resolution> resolutions,
        List<int>? tasks = null) =>
        DecideAsync(projectId, runId, userId, version, resolutions, tasks, null, true);

    public Task<WorkItem> RejectAsync(int projectId, int runId, int userId, int version, string note) =>
        DecideAsync(projectId, runId, userId, version, null, null, note, false);

    private async Task<WorkItem> DecideAsync(
        int projectId, int runId, int userId, int version,
        List<Resolution>? resolutions, List<int>? tasks, string? note, bool approve)
    {
        if (!approve) WorkflowRules.ValidateText(note, 500, true);
        // BR-08：同意造成的所有寫入都在同一交易，任何失敗都回復。
        await using var transaction = await db.Database.BeginTransactionAsync();
        var run = await ClaimDecisionAsync(projectId, runId, userId, note, approve);
        var item = await workItems.GetWorkItemAsync(projectId, run.WorkItemId);
        if (item.StageId != run.StageId || item.ContentVersion != run.ContentVersion)
            throw WorkflowRules.WorkflowError(ErrorCodes.StaleProposal);
        WorkflowRules.CheckVersion(item, version);
        if (approve && await HasOutdatedConflictAsync(run))
        {
            // BR-05：標成過期並保存，使用者才能重新分析；只回復交易會永遠停在同一份不能同意的建議。
            await runs.ReleaseAsStaleAsync(run.Id);
            await transaction.CommitAsync();
            throw WorkflowRules.WorkflowError(ErrorCodes.StaleProposal);
        }
        var (queued, supersededIds) = approve
            ? await ApplyApprovalAsync(projectId, userId, item, run, resolutions, tasks)
            : (new List<AiRun>(), new List<int>());
        item.Version++;
        item.UpdatedAt = DateTime.UtcNow;
        await db.SaveChangesAsync();
        await transaction.CommitAsync();
        foreach (var pending in queued) queue.Notify(pending.Id);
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

    // AI 指出的舊決定已先被別張卡取代時，這份建議沒有看過現在有效的決定。
    private Task<bool> HasOutdatedConflictAsync(AiRun run)
    {
        var proposal = JsonSerializer.Deserialize<Proposal>(run.ProposalJson!, ApiJson.Json)!;
        var conflictIds = proposal.Conflicts.Select(conflict => conflict.KnowledgeId).ToArray();
        return db.KnowledgeEntries.AnyAsync(entry => entry.ProjectId == run.ProjectId &&
            conflictIds.Contains(entry.Id) && entry.SupersededById != null);
    }

    private async Task<(List<AiRun> Queued, List<int> Superseded)> ApplyApprovalAsync(
        int projectId, int userId, WorkItem item, AiRun run, List<Resolution>? resolutions, List<int>? tasks)
    {
        var proposal = JsonSerializer.Deserialize<Proposal>(run.ProposalJson!, ApiJson.Json)!;
        ValidateResolutions(proposal, resolutions);
        proposal = proposal with { Tasks = SelectTasks(proposal.Tasks, tasks) };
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
        var supersededIds = await SupersedeAsync(projectId, item.Id, entry.Id, resolutions!);
        var queued = await CreateTasksAsync(projectId, userId, item, run, proposal);
        await retrieval.IndexAsync(entry);
        return (queued, supersededIds);
    }

    private async Task<List<int>> SupersedeAsync(
        int projectId, int itemId, int replacementId, List<Resolution> resolutions)
    {
        foreach (var resolution in resolutions.Where(resolution => resolution.Action == "supersede"))
        {
            var updated = await db.KnowledgeEntries
                .Where(entry => entry.ProjectId == projectId && entry.Id == resolution.KnowledgeId &&
                    entry.SupersededById == null)
                .ExecuteUpdateAsync(update => update.SetProperty(entry => entry.SupersededById, replacementId));
            if (updated != 1) throw WorkflowRules.WorkflowError(ErrorCodes.StaleProposal);
        }
        // BR-20：同意的是本卡新內容，僅保留人明確選擇並存的舊決定。
        var keptIds = resolutions
            .Where(resolution => resolution.Action == "keep")
            .Select(resolution => resolution.KnowledgeId)
            .ToArray();
        await db.KnowledgeEntries
            .Where(previous => previous.ProjectId == projectId && previous.SourceWorkItemId == itemId &&
                previous.Id != replacementId && previous.SupersededById == null && !keptIds.Contains(previous.Id))
            .ExecuteUpdateAsync(update => update.SetProperty(previous => previous.SupersededById, replacementId));
        return await db.KnowledgeEntries
            .Where(previous => previous.ProjectId == projectId && previous.SupersededById == replacementId)
            .Select(previous => previous.Id)
            .ToListAsync();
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

    // BR-24：只建立人勾選的 task；序號重複或不在清單內就整份拒絕，不猜使用者的意思。
    private static List<TaskDraft> SelectTasks(List<TaskDraft> tasks, List<int>? selected)
    {
        if (selected is null) return tasks;
        if (selected.Distinct().Count() != selected.Count || selected.Any(index => index < 0 || index >= tasks.Count))
            throw new DomainException(ErrorCodes.ValidationFailed, 400, "勾選的 task 不在建議清單內");
        return selected.Order().Select(index => tasks[index]).ToList();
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
        foreach (var task in await NewTasksAsync(projectId, item.Id, proposal.Tasks))
        {
            var child = new WorkItem
            {
                ProjectId = projectId,
                Number = number++,
                Kind = ItemKind.Task,
                ParentId = item.Id,
                StageId = start.Id,
                Title = task.Title.Trim(),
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

    private async Task<List<TaskDraft>> NewTasksAsync(int projectId, int itemId, List<TaskDraft> tasks)
    {
        // BR-20：去除頭尾空白比對，包含這次建議內的重複名稱。
        var titles = (await db.WorkItems
                .Where(child => child.ProjectId == projectId && child.ParentId == itemId &&
                    child.Kind == ItemKind.Task)
                .Select(child => child.Title)
                .ToListAsync())
            .Select(title => title.Trim())
            .ToHashSet(StringComparer.Ordinal);
        return tasks.Where(task => titles.Add(task.Title.Trim())).ToList();
    }
}

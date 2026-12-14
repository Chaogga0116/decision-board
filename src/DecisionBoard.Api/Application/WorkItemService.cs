using DecisionBoard.Api.Controllers.Contracts;
using DecisionBoard.Api.Domain;
using DecisionBoard.Api.Infrastructure;
using Microsoft.EntityFrameworkCore;
using static DecisionBoard.Api.Application.WorkflowRules;

namespace DecisionBoard.Api.Application;

// 負責卡片的建立、內容修改與階段移動；流程變更在同一交易內完成。
public class WorkItemService(BoardDb db, AiRunService runs, RunQueue queue)
{
    public async Task<WorkItem> GetWorkItemAsync(int projectId, int workItemId) =>
        await db.WorkItems.SingleOrDefaultAsync(item => item.ProjectId == projectId && item.Id == workItemId)
        ?? throw new DomainException(ErrorCodes.NotFound, 404, "找不到卡片");

    internal async Task<int> NextWorkItemNumberAsync(int projectId) =>
        (await db.WorkItems
            .Where(item => item.ProjectId == projectId)
            .Select(item => (int?)item.Number)
            .MaxAsync() ?? 0) + 1;

    public async Task<WorkItem> CreateAsync(
        int projectId, int userId, ItemKind kind, string title, string? description, int? parentId)
    {
        ValidateText(title, 200, true);
        ValidateText(description, 8000);
        await using var transaction = await db.Database.BeginTransactionAsync();
        if (parentId.HasValue && (kind != ItemKind.Task ||
            (await GetWorkItemAsync(projectId, parentId.Value)).Kind != ItemKind.Story))
            throw new DomainException(ErrorCodes.ValidationFailed, 400, "父卡片必須是同專案的故事");
        var initialStage = await db.Stages
            .Where(stage => stage.ProjectId == projectId && stage.Kind == kind && stage.IsInitial)
            .SingleAsync();
        var item = new WorkItem
        {
            ProjectId = projectId,
            Number = await NextWorkItemNumberAsync(projectId),
            Kind = kind,
            ParentId = parentId,
            Title = title.Trim(),
            Description = description?.Trim() ?? "",
            CreatedById = userId,
            StageId = initialStage.Id
        };
        db.WorkItems.Add(item);
        await db.SaveChangesAsync();
        var run = initialStage.AgentId.HasValue ? await runs.EnqueueAsync(item, initialStage) : null;
        await db.SaveChangesAsync();
        await transaction.CommitAsync();
        if (run is not null) queue.Notify(run.Id);
        return item;
    }

    public async Task<WorkItem> EditAsync(
        int projectId, int workItemId, int version, string title, string? description)
    {
        ValidateText(title, 200, true);
        ValidateText(description, 8000);
        await using var transaction = await db.Database.BeginTransactionAsync();
        var item = await GetWorkItemAsync(projectId, workItemId);
        CheckVersion(item, version);
        var body = description?.Trim() ?? "";
        // BR-05：只在內容改變時淘汰建議，避免同意舊內容。
        if (item.Title != title.Trim() || item.Description != body)
        {
            item.ContentVersion++;
            await runs.MarkPendingRunsStaleAsync(workItemId);
        }
        item.Title = title.Trim();
        item.Description = body;
        item.Version++;
        item.UpdatedAt = DateTime.UtcNow;
        await db.SaveChangesAsync();
        await transaction.CommitAsync();
        return item;
    }

    public async Task<WorkItem> MoveAsync(int projectId, int workItemId, int version, int targetStageId)
    {
        await using var transaction = await db.Database.BeginTransactionAsync();
        var item = await GetWorkItemAsync(projectId, workItemId);
        CheckVersion(item, version);
        var target = await ValidateMoveAsync(projectId, item, targetStageId);
        await runs.MarkPendingRunsStaleAsync(workItemId);
        item.StageId = target.Id;
        item.Version++;
        item.UpdatedAt = DateTime.UtcNow;
        var approved = await runs.HasApprovalAsync(item, target.Id);
        // BR-03：同內容已同意的分析可重用，不消耗重跑次數。
        var run = target.AgentId.HasValue && !approved ? await runs.EnqueueAsync(item, target) : null;
        await db.SaveChangesAsync();
        await transaction.CommitAsync();
        if (run is not null) queue.Notify(run.Id);
        return item;
    }

    private async Task<Stage> ValidateMoveAsync(int projectId, WorkItem item, int targetStageId)
    {
        var stage = await db.Stages.SingleAsync(stage => stage.ProjectId == projectId && stage.Id == item.StageId);
        var allowed = await db.StageTransitions
            .Where(transition => transition.FromStageId == stage.Id)
            .Select(transition => transition.ToStageId)
            .ToArrayAsync();
        var target = await db.Stages
            .SingleOrDefaultAsync(stage => stage.ProjectId == projectId && stage.Id == targetStageId);
        if (target is null) throw new DomainException(ErrorCodes.NotFound, 404, "找不到階段");
        // BR-01：只能走已設定的路徑，不能藉由直接指定階段跳過流程。
        if (target.Kind != item.Kind || !allowed.Contains(target.Id))
            throw WorkflowError(ErrorCodes.TransitionNotAllowed, new { allowedStages = allowed });
        // BR-04：往前需要同內容版本的同意，往回則允許重新整理需求。
        if (stage.RequiresApproval && target.Order > stage.Order && !await runs.HasApprovalAsync(item, stage.Id))
            throw WorkflowError(ErrorCodes.ApprovalRequired);
        // BR-10：故事不能早於其子工作完成。
        if (item.Kind == ItemKind.Story && target.IsTerminal && await HasOpenChildrenAsync(projectId, item.Id))
            throw WorkflowError(ErrorCodes.ChildrenNotDone);
        return target;
    }

    private Task<bool> HasOpenChildrenAsync(int projectId, int workItemId) =>
        db.WorkItems.AnyAsync(item => item.ProjectId == projectId && item.ParentId == workItemId &&
            !db.Stages.Any(stage => stage.ProjectId == projectId && stage.Id == item.StageId && stage.IsTerminal));

    public async Task<WorkItemDetailResponse> DetailAsync(int projectId, int workItemId)
    {
        var item = await GetWorkItemAsync(projectId, workItemId);
        var runs = await db.AiRuns
            .AsNoTracking()
            .Where(run => run.ProjectId == projectId && run.WorkItemId == workItemId)
            .OrderByDescending(run => run.Id)
            .ToListAsync();
        var children = await db.WorkItems
            .Where(item => item.ProjectId == projectId && item.ParentId == workItemId)
            .ToListAsync();
        return new(WorkItemResponse.From(item), runs.Select(AiRunResponse.From).ToList(),
            children.Select(WorkItemResponse.From).ToList());
    }
}

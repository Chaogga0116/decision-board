using DecisionBoard.Api.Controllers.Contracts;
using DecisionBoard.Api.Domain;
using DecisionBoard.Api.Infrastructure;
using Microsoft.EntityFrameworkCore;
using static DecisionBoard.Api.Application.WorkflowRules;

namespace DecisionBoard.Api.Application;

// 負責 AI 工作的排入、重跑與過期處理；提交完成後才通知背景工作。
public class AiRunService(BoardDb db, RunQueue queue)
{
    // 有說明的是核對工作；階段換過用途時，核對通過不能當成提案已同意，反過來也一樣。
    public Task<bool> HasApprovalAsync(WorkItem item, int stageId) => db.AiRuns.AnyAsync(run =>
        run.ProjectId == item.ProjectId && run.WorkItemId == item.Id && run.StageId == stageId &&
        run.ContentVersion == item.ContentVersion && run.Note == null && run.Status == RunStatus.Approved);

    // BR-22：核對看的是「這次做的」，所以只認最近一次的結果；提案只要內容沒變就沿用。
    public async Task<bool> IsClearedAsync(WorkItem item, Stage stage)
    {
        if (!await IsReviewStageAsync(stage)) return await HasApprovalAsync(item, stage.Id);
        var latest = await db.AiRuns
            .Where(run => run.ProjectId == item.ProjectId && run.WorkItemId == item.Id && run.StageId == stage.Id &&
                run.ContentVersion == item.ContentVersion && run.Note != null)
            .OrderByDescending(run => run.Id)
            .Select(run => (RunStatus?)run.Status)
            .FirstOrDefaultAsync();
        return latest == RunStatus.Approved;
    }

    public async Task<bool> IsReviewStageAsync(Stage stage) => stage.AgentId.HasValue &&
        await db.Agents.AnyAsync(agent => agent.Id == stage.AgentId && agent.Mode == AgentMode.Review);

    public async Task<AiRun> GetRunAsync(int projectId, int runId) =>
        await db.AiRuns.AsNoTracking().SingleOrDefaultAsync(run => run.ProjectId == projectId && run.Id == runId)
        ?? throw new DomainException(ErrorCodes.NotFound, 404, "找不到工作");

    public Task MarkPendingRunsStaleAsync(int workItemId) => db.AiRuns
        .Where(run => run.WorkItemId == workItemId &&
            (run.Status == RunStatus.Queued || run.Status == RunStatus.Running ||
             run.Status == RunStatus.AwaitingApproval))
        .ExecuteUpdateAsync(update => update.SetProperty(run => run.Status, RunStatus.Stale));

    // BR-05：核對結果會自己移動卡片，階段改綁當下就作廢進行中的核對，換回來也不會復活。
    public Task MarkReviewsStaleAsync(IReadOnlyCollection<int> stageIds) => db.AiRuns
        .Where(run => stageIds.Contains(run.StageId) && run.Note != null &&
            (run.Status == RunStatus.Queued || run.Status == RunStatus.Running))
        .ExecuteUpdateAsync(update => update.SetProperty(run => run.Status, RunStatus.Stale));

    public Task ReleaseAsStaleAsync(int runId) => db.AiRuns
        .Where(run => run.Id == runId)
        .ExecuteUpdateAsync(update => update
            .SetProperty(run => run.Status, RunStatus.Stale)
            .SetProperty(run => run.DecidedById, (int?)null)
            .SetProperty(run => run.DecidedAt, (DateTime?)null));

    public async Task<AiRun> EnqueueAsync(WorkItem item, Stage stage, bool splitTasks = true, string? note = null)
    {
        // BR-22：所有入口都經過這裡；核對看的是「這次做了什麼」，沒有說明就不能排入。
        note = await IsReviewStageAsync(stage) ? note?.Trim() ?? "" : null;
        if (note == "") throw new DomainException(ErrorCodes.ValidationFailed, 400, "送核對前要寫下這次做了什麼");
        // BR-11：同版內容（核對再加上同一段說明）最多三次，避免無限重跑。
        var count = await db.AiRuns.CountAsync(run => run.ProjectId == item.ProjectId &&
            run.WorkItemId == item.Id && run.StageId == stage.Id && run.ContentVersion == item.ContentVersion &&
            run.Note == note);
        if (count >= 3) throw WorkflowError(ErrorCodes.RunLimitReached);
        var run = new AiRun
        {
            ProjectId = item.ProjectId,
            WorkItemId = item.Id,
            StageId = stage.Id,
            AgentId = stage.AgentId!.Value,
            ContentVersion = item.ContentVersion,
            SplitTasks = splitTasks,
            Note = note
        };
        db.AiRuns.Add(run);
        return run;
    }

    public async Task<AiRun> RetryAsync(int projectId, int workItemId)
    {
        await using var transaction = await db.Database.BeginTransactionAsync();
        var item = await db.WorkItems
            .SingleOrDefaultAsync(item => item.ProjectId == projectId && item.Id == workItemId)
            ?? throw new DomainException(ErrorCodes.NotFound, 404, "找不到卡片");
        var stage = await db.Stages.SingleAsync(stage => stage.ProjectId == projectId && stage.Id == item.StageId);
        // BR-11：只檢查所在階段與目前內容，舊版本已同意、更早一次核對通過，都不應擋住重新分析。
        var blocked = await db.AiRuns.AnyAsync(run => run.ProjectId == projectId &&
            run.WorkItemId == workItemId && run.StageId == stage.Id && run.ContentVersion == item.ContentVersion &&
            (run.Status == RunStatus.Queued || run.Status == RunStatus.Running ||
             run.Status == RunStatus.AwaitingApproval));
        if (!stage.AgentId.HasValue || blocked || await IsClearedAsync(item, stage))
            throw WorkflowError(ErrorCodes.RunNotRetryable);
        var previous = await db.AiRuns
            .Where(run => run.ProjectId == projectId && run.WorkItemId == workItemId && run.StageId == stage.Id)
            .OrderByDescending(run => run.Id)
            .FirstOrDefaultAsync();
        var run = await EnqueueAsync(item, stage, previous?.SplitTasks ?? true, previous?.Note);
        await db.SaveChangesAsync();
        await transaction.CommitAsync();
        queue.Notify(run.Id);
        return run;
    }
}

using DecisionBoard.Api.Controllers.Contracts;
using DecisionBoard.Api.Domain;
using DecisionBoard.Api.Infrastructure;
using Microsoft.EntityFrameworkCore;
using static DecisionBoard.Api.Application.WorkflowRules;

namespace DecisionBoard.Api.Application;

// 負責 AI 工作的排入、重跑與過期處理；提交完成後才通知背景工作。
public class AiRunService(BoardDb db, RunQueue queue)
{
    public Task<bool> HasApprovalAsync(WorkItem item, int stageId) => db.AiRuns.AnyAsync(run =>
        run.ProjectId == item.ProjectId && run.WorkItemId == item.Id && run.StageId == stageId &&
        run.ContentVersion == item.ContentVersion && run.Status == RunStatus.Approved);

    public async Task<AiRun> GetRunAsync(int projectId, int runId) =>
        await db.AiRuns.AsNoTracking().SingleOrDefaultAsync(run => run.ProjectId == projectId && run.Id == runId)
        ?? throw new DomainException(ErrorCodes.NotFound, 404, "找不到工作");

    public Task MarkPendingRunsStaleAsync(int workItemId) => db.AiRuns
        .Where(run => run.WorkItemId == workItemId &&
            (run.Status == RunStatus.Queued || run.Status == RunStatus.Running ||
             run.Status == RunStatus.AwaitingApproval))
        .ExecuteUpdateAsync(update => update.SetProperty(run => run.Status, RunStatus.Stale));

    public Task ReleaseAsStaleAsync(int runId) => db.AiRuns
        .Where(run => run.Id == runId)
        .ExecuteUpdateAsync(update => update
            .SetProperty(run => run.Status, RunStatus.Stale)
            .SetProperty(run => run.DecidedById, (int?)null)
            .SetProperty(run => run.DecidedAt, (DateTime?)null));

    public async Task<AiRun> EnqueueAsync(WorkItem item, Stage stage)
    {
        // BR-11：沒有同意過的同版分析最多三次，避免無限重跑。
        var count = await db.AiRuns.CountAsync(run => run.ProjectId == item.ProjectId &&
            run.WorkItemId == item.Id && run.StageId == stage.Id && run.ContentVersion == item.ContentVersion);
        if (count >= 3) throw WorkflowError(ErrorCodes.RunLimitReached);
        var run = new AiRun
        {
            ProjectId = item.ProjectId,
            WorkItemId = item.Id,
            StageId = stage.Id,
            AgentId = stage.AgentId!.Value,
            ContentVersion = item.ContentVersion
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
        // BR-11：只檢查所在階段與目前內容，舊版本已同意不應擋住重新分析。
        var blocked = await db.AiRuns.AnyAsync(run => run.ProjectId == projectId &&
            run.WorkItemId == workItemId && run.StageId == stage.Id && run.ContentVersion == item.ContentVersion &&
            (run.Status == RunStatus.Queued || run.Status == RunStatus.Running ||
             run.Status == RunStatus.AwaitingApproval || run.Status == RunStatus.Approved));
        if (!stage.AgentId.HasValue || blocked)
            throw WorkflowError(ErrorCodes.RunNotRetryable);
        var run = await EnqueueAsync(item, stage);
        await db.SaveChangesAsync();
        await transaction.CommitAsync();
        queue.Notify(run.Id);
        return run;
    }
}

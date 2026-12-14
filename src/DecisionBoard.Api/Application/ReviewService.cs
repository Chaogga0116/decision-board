using System.Text.Json;
using DecisionBoard.Api.Domain;
using DecisionBoard.Api.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace DecisionBoard.Api.Application;

// 保存核對結果並移動卡片：通過就往前一階段，不符就退回前一階段。AI 只能走流程已設定的路徑。
public class ReviewService(BoardDb db, WorkItemService workItems, RunQueue queue)
{
    public async Task CompleteAsync(AiRun run, ReviewReport report, string provider, string? model)
    {
        await using var transaction = await db.Database.BeginTransactionAsync();
        // BR-05：核對途中卡片被移走或改過內容，工作已是過期；階段改綁別的 Agent 也一樣，晚到的結果不採用。
        var claimed = await db.AiRuns
            .Where(saved => saved.Id == run.Id && saved.Status == RunStatus.Running &&
                db.Stages.Any(stage => stage.Id == saved.StageId && stage.AgentId == saved.AgentId))
            .ExecuteUpdateAsync(update => update
                .SetProperty(saved => saved.Status, report.Passed ? RunStatus.Approved : RunStatus.Rejected)
                .SetProperty(saved => saved.ReviewJson, JsonSerializer.Serialize(report, ApiJson.Json))
                .SetProperty(saved => saved.DecidedAt, DateTime.UtcNow)
                .SetProperty(saved => saved.Provider, provider)
                .SetProperty(saved => saved.Model, model));
        if (claimed != 1)
        {
            await db.AiRuns
                .Where(saved => saved.Id == run.Id && saved.Status == RunStatus.Running)
                .ExecuteUpdateAsync(update => update.SetProperty(saved => saved.Status, RunStatus.Stale));
            await transaction.CommitAsync();
            return;
        }
        var item = await workItems.GetWorkItemAsync(run.ProjectId, run.WorkItemId);
        var target = await FindTargetAsync(item, report.Passed);
        AiRun? next = null;
        if (target is not null)
        {
            next = await workItems.EnterStageAsync(item, target, true, run.Note);
            await db.AiRuns
                .Where(saved => saved.Id == run.Id)
                .ExecuteUpdateAsync(update => update.SetProperty(saved => saved.MovedToStageId, target.Id));
        }
        await db.SaveChangesAsync();
        await transaction.CommitAsync();
        if (next is not null) queue.Notify(next.Id);
    }

    // BR-22：取流程允許、順序最接近的下一個（或上一個）階段；終點要由人放，沒有合適的就留在原地。
    // 退回是要人重做，所以跳過其他核對階段，不會自己來回重跑。
    private async Task<Stage?> FindTargetAsync(WorkItem item, bool forward)
    {
        var current = await db.Stages.SingleAsync(stage => stage.Id == item.StageId);
        var stages = await db.Stages
            .Where(stage => stage.Kind == item.Kind && !stage.IsTerminal && db.StageTransitions
                .Any(path => path.FromStageId == current.Id && path.ToStageId == stage.Id) &&
                (forward || !db.Agents.Any(agent => agent.Id == stage.AgentId && agent.Mode == AgentMode.Review)))
            .ToListAsync();
        return forward
            ? stages.Where(stage => stage.Order > current.Order).MinBy(stage => stage.Order)
            : stages.Where(stage => stage.Order < current.Order).MaxBy(stage => stage.Order);
    }
}

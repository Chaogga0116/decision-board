using DecisionBoard.Api.Controllers.Contracts;
using DecisionBoard.Api.Domain;
using DecisionBoard.Api.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace DecisionBoard.Api.Application;

public class WorkflowService(BoardDb db)
{
    public async Task<WorkflowResponse> GetAsync(int projectId)
    {
        var version = await db.Projects.Where(p => p.Id == projectId).Select(p => p.WorkflowVersion).SingleAsync();
        var stages = await db.Stages.Where(s => s.ProjectId == projectId).OrderBy(s => s.Id).ToListAsync();
        var ids = stages.Select(s => s.Id).ToArray();
        var paths = await db.StageTransitions.Where(t => ids.Contains(t.FromStageId)).ToListAsync();
        return new(version, stages.Select(s => new WorkflowStage(s.Id.ToString(), s.Id, s.Kind, s.Name,
            s.Order, s.IsInitial, s.IsTerminal, s.AgentId, s.RequiresApproval)).ToList(),
            paths.Select(t => new WorkflowTransition(t.FromStageId.ToString(), t.ToStageId.ToString())).ToList());
    }

    public async Task<WorkflowResponse> SaveAsync(int projectId, WorkflowRequest request)
    {
        await using var transaction = await db.Database.BeginTransactionAsync();
        var claimed = await db.Projects.Where(p => p.Id == projectId && p.WorkflowVersion == request.Version)
            .ExecuteUpdateAsync(update => update.SetProperty(p => p.WorkflowVersion, p => p.WorkflowVersion + 1));
        if (claimed != 1) throw new DomainException(ErrorCodes.VersionConflict, 409, "流程已被修改，請重新讀取");
        var stages = await db.Stages.Where(s => s.ProjectId == projectId).ToListAsync();
        var agents = await db.Agents.Where(a => a.ProjectId == projectId).Select(a => a.Id).ToListAsync();
        var reasons = WorkflowValidator.Validate(request.Stages, request.Transitions, stages, agents.ToHashSet());
        if (reasons.Count > 0)
            throw new DomainException(ErrorCodes.WorkflowInvalid, 422, "流程設定不完整", new { reasons });
        await ReplaceStagesAsync(projectId, stages, request);
        await transaction.CommitAsync();
        return await GetAsync(projectId);
    }

    private async Task ReplaceStagesAsync(int projectId, List<Stage> stages, WorkflowRequest request)
    {
        var ids = stages.Select(s => s.Id).ToArray();
        var removed = stages.Where(s => !request.Stages.Any(input => input.Id == s.Id)).ToArray();
        var removedIds = removed.Select(s => s.Id).ToArray();
        var cards = await db.WorkItems.Where(i => i.ProjectId == projectId && removedIds.Contains(i.StageId))
            .GroupBy(i => i.StageId).Select(g => new { id = g.Key, count = g.Count() }).ToListAsync();
        if (cards.Count > 0)
            throw new DomainException(ErrorCodes.StageInUse, 409, "還有卡片的階段不能刪除", new
            {
                stages = cards.Select(c => new { name = stages.Single(s => s.Id == c.id).Name, c.count }).ToArray()
            });
        await db.StageTransitions.Where(t => ids.Contains(t.FromStageId) || ids.Contains(t.ToStageId))
            .ExecuteDeleteAsync();
        db.Stages.RemoveRange(removed);
        var byKey = new Dictionary<string, Stage>();
        foreach (var input in request.Stages)
        {
            var stage = input.Id.HasValue ? stages.Single(s => s.Id == input.Id) : new Stage { ProjectId = projectId };
            if (!input.Id.HasValue) db.Stages.Add(stage);
            Apply(stage, input);
            byKey.Add(input.Key, stage);
        }
        await db.SaveChangesAsync();
        foreach (var path in request.Transitions.Distinct())
            db.StageTransitions.Add(new()
            {
                FromStageId = byKey[path.FromKey].Id, ToStageId = byKey[path.ToKey].Id
            });
        await db.SaveChangesAsync();
    }

    private static void Apply(Stage stage, WorkflowStage input)
    {
        stage.Kind = input.Kind;
        stage.Name = input.Name.Trim();
        stage.Order = input.Order;
        stage.IsInitial = input.IsInitial;
        stage.IsTerminal = input.IsTerminal;
        stage.AgentId = input.AgentId;
        stage.RequiresApproval = input.RequiresApproval;
    }
}

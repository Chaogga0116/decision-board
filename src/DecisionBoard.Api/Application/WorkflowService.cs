using DecisionBoard.Api.Controllers.Contracts;
using DecisionBoard.Api.Domain;
using DecisionBoard.Api.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace DecisionBoard.Api.Application;

// 讀取與整份儲存專案流程，先驗證規則，再於同一交易替換階段與路徑。
public class WorkflowService(BoardDb db, AiRunService runs)
{
    public Task<WorkflowResponse> GetAsync(int projectId) => db.SnapshotAsync(() => ReadAsync(projectId));

    private async Task<WorkflowResponse> ReadAsync(int projectId)
    {
        var version = await db.Projects
            .Where(project => project.Id == projectId)
            .Select(project => project.WorkflowVersion)
            .SingleAsync();
        var stages = await db.Stages
            .Where(stage => stage.ProjectId == projectId)
            .OrderBy(stage => stage.Id)
            .ToListAsync();
        var ids = stages.Select(stage => stage.Id).ToArray();
        var paths = await db.StageTransitions.Where(path => ids.Contains(path.FromStageId)).ToListAsync();
        var stageResponses = stages
            .Select(stage => new WorkflowStage(stage.Id.ToString(), stage.Id, stage.Kind, stage.Name,
                stage.Order, stage.IsInitial, stage.IsTerminal, stage.AgentId, stage.RequiresApproval))
            .ToList();
        var pathResponses = paths
            .Select(path => new WorkflowTransition(path.FromStageId.ToString(), path.ToStageId.ToString()))
            .ToList();
        return new(version, stageResponses, pathResponses);
    }

    public async Task<WorkflowResponse> SaveAsync(int projectId, WorkflowRequest request)
    {
        await using var transaction = await db.Database.BeginTransactionAsync();
        // BR-15：先在交易內取得版本，避免兩位管理者互相覆蓋整份流程。
        var claimed = await db.Projects
            .Where(project => project.Id == projectId && project.WorkflowVersion == request.Version)
            .ExecuteUpdateAsync(update => update.SetProperty(project => project.WorkflowVersion,
                project => project.WorkflowVersion + 1));
        if (claimed != 1) throw new DomainException(ErrorCodes.VersionConflict, 409, "流程已被修改，請重新讀取");
        var stages = await db.Stages.Where(stage => stage.ProjectId == projectId).ToListAsync();
        var agents = await db.Agents
            .Where(agent => agent.ProjectId == projectId)
            .Select(agent => new { agent.Id, agent.Mode })
            .ToListAsync();
        // BR-13：整份驗證通過後才替換，任何違規都連同版本一起回復。
        var reasons = WorkflowValidator.Validate(request.Stages, request.Transitions, stages,
            agents.Select(agent => agent.Id).ToHashSet(),
            agents.Where(agent => agent.Mode == AgentMode.Review).Select(agent => agent.Id).ToHashSet());
        if (reasons.Count > 0)
            throw new DomainException(ErrorCodes.WorkflowInvalid, 422, "流程設定不完整", new { reasons });
        await ReplaceStagesAsync(projectId, stages, request);
        // BR-15：回應在提交前讀好；提交後再讀，可能拿到別人剛存的版本號，下次儲存就會蓋掉對方。
        var saved = await ReadAsync(projectId);
        await transaction.CommitAsync();
        return saved;
    }

    private async Task ReplaceStagesAsync(int projectId, List<Stage> stages, WorkflowRequest request)
    {
        var ids = stages.Select(stage => stage.Id).ToArray();
        var removed = stages.Where(stage => !request.Stages.Any(input => input.Id == stage.Id)).ToArray();
        await EnsureStagesUnusedAsync(projectId, removed);
        await db.StageTransitions
            .Where(path => ids.Contains(path.FromStageId) || ids.Contains(path.ToStageId))
            .ExecuteDeleteAsync();
        db.Stages.RemoveRange(removed);
        await runs.MarkReviewsStaleAsync(stages
            .Where(stage => request.Stages.Any(input => input.Id == stage.Id && input.AgentId != stage.AgentId))
            .Select(stage => stage.Id)
            .ToArray());
        var byKey = new Dictionary<string, Stage>();
        foreach (var input in request.Stages)
        {
            var stage = input.Id.HasValue
                ? stages.Single(stage => stage.Id == input.Id)
                : new Stage { ProjectId = projectId };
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

    private async Task EnsureStagesUnusedAsync(int projectId, Stage[] removed)
    {
        // BR-14：被刪階段若仍有卡片，保留原流程並回報各階段卡片數。
        var removedIds = removed.Select(stage => stage.Id).ToArray();
        var cards = await db.WorkItems
            .Where(item => item.ProjectId == projectId && removedIds.Contains(item.StageId))
            .GroupBy(item => item.StageId)
            .Select(group => new { id = group.Key, count = group.Count() })
            .ToListAsync();
        if (cards.Count > 0)
            throw new DomainException(ErrorCodes.StageInUse, 409, "還有卡片的階段不能刪除", new
            {
                stages = cards
                    .Select(card => new { name = removed.Single(stage => stage.Id == card.id).Name, card.count })
                    .ToArray()
            });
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

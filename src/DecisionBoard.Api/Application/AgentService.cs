using DecisionBoard.Api.Controllers.Contracts;
using DecisionBoard.Api.Domain;
using DecisionBoard.Api.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace DecisionBoard.Api.Application;

// 管理專案的 Agent 與使用的 Skill；仍被階段或工作使用的 Agent 不能刪，也不能換用途。
public class AgentService(BoardDb db)
{
    public async Task<List<AgentResponse>> ListAsync(int projectId) =>
        (await db.Agents
            .Include(agent => agent.Skills)
            .Where(agent => agent.ProjectId == projectId)
            .OrderBy(agent => agent.Id)
            .ToListAsync())
        .Select(AgentResponse.From)
        .ToList();

    public async Task<AgentResponse> SaveAsync(int projectId, int? id, AgentRequest request)
    {
        await using var transaction = await db.Database.BeginTransactionAsync();
        var agent = id.HasValue ? await FindAsync(projectId, id.Value) : new Agent { ProjectId = projectId };
        WorkflowRules.ValidateText(request.Name, 50, true);
        WorkflowRules.ValidateText(request.Instructions, 4000, true);
        var name = request.Name.Trim();
        if (await db.Agents.AnyAsync(agent => agent.ProjectId == projectId && agent.Id != id && agent.Name == name))
            throw new DomainException(ErrorCodes.NameInUse, 409, "名稱已被使用");
        if (!id.HasValue && await db.Agents.CountAsync(agent => agent.ProjectId == projectId) >= 20)
            throw new DomainException(ErrorCodes.LimitReached, 409, "每個專案最多 20 個 Agent");
        var skills = await db.Skills
            .Where(skill => skill.ProjectId == projectId && request.SkillIds.Contains(skill.Id))
            .ToListAsync();
        if (skills.Count != request.SkillIds.Distinct().Count())
            throw new DomainException(ErrorCodes.ValidationFailed, 400, "Skill 必須屬於本專案");
        // BR-16：用途決定工作怎麼跑、卡片會不會自己移動，使用中不能換。
        if (id.HasValue && agent.Mode != request.Mode) await EnsureUnusedAsync(projectId, id.Value);
        agent.Name = name;
        agent.Instructions = request.Instructions.Trim();
        agent.Mode = request.Mode;
        agent.AllowCreateTasks = request.AllowCreateTasks;
        agent.Skills = skills;
        if (!id.HasValue) db.Agents.Add(agent);
        await db.SaveChangesAsync();
        await transaction.CommitAsync();
        return AgentResponse.From(agent);
    }

    public async Task DeleteAsync(int projectId, int id)
    {
        await using var transaction = await db.Database.BeginTransactionAsync();
        var agent = await FindAsync(projectId, id);
        await EnsureUnusedAsync(projectId, id);
        db.Agents.Remove(agent);
        await db.SaveChangesAsync();
        await transaction.CommitAsync();
    }

    private async Task EnsureUnusedAsync(int projectId, int id)
    {
        // BR-16：階段仍綁定的 Agent 不能刪，避免後續進入階段時找不到設定。
        if (await db.Stages.AnyAsync(stage => stage.ProjectId == projectId && stage.AgentId == id))
            throw new DomainException(ErrorCodes.AgentInUse, 409, "仍有階段使用這個 Agent");
        // BR-16：改綁階段不代表舊工作已結束，同意或執行時仍會用到原 Agent。
        if (await db.AiRuns.AnyAsync(run => run.ProjectId == projectId && run.AgentId == id &&
            (run.Status == RunStatus.Queued || run.Status == RunStatus.Running ||
             run.Status == RunStatus.AwaitingApproval)))
            throw new DomainException(ErrorCodes.AgentInUse, 409, "這個 Agent 還有工作還沒結束");
    }

    private async Task<Agent> FindAsync(int projectId, int id) =>
        await db.Agents
            .Include(agent => agent.Skills)
            .SingleOrDefaultAsync(agent => agent.ProjectId == projectId && agent.Id == id)
        ?? throw new DomainException(ErrorCodes.NotFound, 404, "找不到 Agent");
}

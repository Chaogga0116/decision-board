using DecisionBoard.Api.Controllers.Contracts;
using DecisionBoard.Api.Domain;
using DecisionBoard.Api.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace DecisionBoard.Api.Application;

public class AgentService(BoardDb db)
{
    public async Task<List<AgentResponse>> ListAsync(int projectId) =>
        (await db.Agents.Include(a => a.Skills).Where(a => a.ProjectId == projectId).OrderBy(a => a.Id)
            .ToListAsync()).Select(AgentResponse.From).ToList();

    public async Task<AgentResponse> SaveAsync(int projectId, int? id, AgentRequest request)
    {
        await using var transaction = await db.Database.BeginTransactionAsync();
        var agent = id.HasValue ? await FindAsync(projectId, id.Value) : new Agent { ProjectId = projectId };
        WorkflowRules.ValidateText(request.Name, 50, true);
        WorkflowRules.ValidateText(request.Instructions, 4000, true);
        var name = request.Name.Trim();
        if (await db.Agents.AnyAsync(a => a.ProjectId == projectId && a.Id != id && a.Name == name))
            throw new DomainException(ErrorCodes.NameInUse, 409, "名稱已被使用");
        if (!id.HasValue && await db.Agents.CountAsync(a => a.ProjectId == projectId) >= 20)
            throw new DomainException(ErrorCodes.LimitReached, 409, "每個專案最多 20 個 Agent");
        var skills = await db.Skills.Where(s => s.ProjectId == projectId && request.SkillIds.Contains(s.Id))
            .ToListAsync();
        if (skills.Count != request.SkillIds.Distinct().Count())
            throw new DomainException(ErrorCodes.ValidationFailed, 400, "Skill 必須屬於本專案");
        agent.Name = name;
        agent.Instructions = request.Instructions.Trim();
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
        if (await db.Stages.AnyAsync(s => s.ProjectId == projectId && s.AgentId == id))
            throw new DomainException(ErrorCodes.AgentInUse, 409, "仍有階段使用這個 Agent");
        db.Agents.Remove(agent);
        await db.SaveChangesAsync();
        await transaction.CommitAsync();
    }

    private async Task<Agent> FindAsync(int projectId, int id) =>
        await db.Agents.Include(a => a.Skills).SingleOrDefaultAsync(a => a.ProjectId == projectId && a.Id == id)
        ?? throw new DomainException(ErrorCodes.NotFound, 404, "找不到 Agent");
}

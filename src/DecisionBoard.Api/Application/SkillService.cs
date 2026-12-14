using DecisionBoard.Api.Controllers.Contracts;
using DecisionBoard.Api.Domain;
using DecisionBoard.Api.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace DecisionBoard.Api.Application;

public class SkillService(BoardDb db)
{
    public async Task<List<SkillResponse>> ListAsync(int projectId) =>
        (await db.Skills.Where(s => s.ProjectId == projectId).OrderBy(s => s.Id).ToListAsync())
            .Select(SkillResponse.From).ToList();

    public async Task<SkillResponse> SaveAsync(int projectId, int? id, SkillRequest request)
    {
        await using var transaction = await db.Database.BeginTransactionAsync();
        var skill = id.HasValue ? await FindAsync(projectId, id.Value) : new Skill { ProjectId = projectId };
        WorkflowRules.ValidateText(request.Name, 50, true);
        WorkflowRules.ValidateText(request.Instructions, 4000, true);
        var name = request.Name.Trim();
        if (await db.Skills.AnyAsync(s => s.ProjectId == projectId && s.Id != id && s.Name == name))
            throw new DomainException(ErrorCodes.NameInUse, 409, "名稱已被使用");
        if (!id.HasValue && await db.Skills.CountAsync(s => s.ProjectId == projectId) >= 20)
            throw new DomainException(ErrorCodes.LimitReached, 409, "每個專案最多 20 個 Skill");
        skill.Name = name;
        skill.Instructions = request.Instructions.Trim();
        if (!id.HasValue) db.Skills.Add(skill);
        await db.SaveChangesAsync();
        await transaction.CommitAsync();
        return SkillResponse.From(skill);
    }

    public async Task DeleteAsync(int projectId, int id)
    {
        await using var transaction = await db.Database.BeginTransactionAsync();
        var skill = await FindAsync(projectId, id);
        if (await db.Agents.AnyAsync(a => a.Skills.Any(s => s.Id == id)))
            throw new DomainException(ErrorCodes.SkillInUse, 409, "仍有 Agent 使用這個 Skill");
        db.Skills.Remove(skill);
        await db.SaveChangesAsync();
        await transaction.CommitAsync();
    }

    private async Task<Skill> FindAsync(int projectId, int id) =>
        await db.Skills.SingleOrDefaultAsync(s => s.ProjectId == projectId && s.Id == id)
        ?? throw new DomainException(ErrorCodes.NotFound, 404, "找不到 Skill");
}

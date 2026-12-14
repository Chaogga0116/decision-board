using DecisionBoard.Api.Controllers.Contracts;
using DecisionBoard.Api.Domain;
using DecisionBoard.Api.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace DecisionBoard.Api.Application;

// 檢查成員與操作權限，並提供使用者可見的專案看板。
public class ProjectAccess(BoardDb db)
{
    public async Task RequireAsync(int projectId, int userId, Role minimum = Role.Viewer)
    {
        var member = await db.ProjectMembers
            .AsNoTracking()
            .SingleOrDefaultAsync(member => member.ProjectId == projectId && member.UserId == userId);
        if (member is null) throw new DomainException(ErrorCodes.NotFound, 404, "找不到資料");
        if (member.Role < minimum) throw new DomainException(ErrorCodes.Forbidden, 403, "沒有操作權限");
    }

    public Task<List<ProjectResponse>> ProjectsAsync(int userId)
    {
        var query =
            from member in db.ProjectMembers
            join project in db.Projects on member.ProjectId equals project.Id
            where member.UserId == userId
            select new ProjectResponse(project.Id, project.Name, member.Role);
        return query.ToListAsync();
    }

    public async Task<BoardResponse> BoardAsync(int projectId)
    {
        var stages = await db.Stages
            .Where(stage => stage.ProjectId == projectId)
            .OrderBy(stage => stage.Order)
            .ToListAsync();
        var stageIds = stages.Select(stage => stage.Id).ToArray();
        var transitions = await db.StageTransitions
            .Where(transition => stageIds.Contains(transition.FromStageId) && stageIds.Contains(transition.ToStageId))
            .ToListAsync();
        var workItems = await db.WorkItems
            .Where(item => item.ProjectId == projectId)
            .OrderBy(item => item.Number)
            .ToListAsync();
        return new(
            stages.Select(StageResponse.From).ToList(),
            transitions.Select(StageTransitionResponse.From).ToList(),
            workItems.Select(WorkItemResponse.From).ToList(),
            await LatestRunsAsync(projectId));
    }

    private async Task<List<LatestRunResponse>> LatestRunsAsync(int projectId)
    {
        // 只看目前階段與目前內容版本，內容改過或卡片移走後，舊狀態就不再出現。
        var query =
            from item in db.WorkItems
            from run in db.AiRuns
            where item.ProjectId == projectId && run.WorkItemId == item.Id &&
                run.StageId == item.StageId && run.ContentVersion == item.ContentVersion
            orderby run.Id
            select new { run.WorkItemId, run.Status };
        var runs = await query.ToListAsync();
        return runs
            .GroupBy(run => run.WorkItemId)
            .Select(group => new LatestRunResponse(group.Key, group.Last().Status))
            .ToList();
    }
}

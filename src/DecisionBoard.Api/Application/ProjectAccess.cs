using System.Text.Json;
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

    // 卡片、AI 工作與核對報告要是同一刻的，否則畫面會以為沒有工作在跑而停止更新。
    public Task<BoardResponse> BoardAsync(int projectId) => db.SnapshotAsync(() => ReadBoardAsync(projectId));

    private async Task<BoardResponse> ReadBoardAsync(int projectId)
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
            await LatestRunsAsync(projectId),
            await LatestReviewsAsync(projectId),
            await MembersAsync(projectId),
            await db.Agents
                .Where(agent => agent.ProjectId == projectId)
                .Select(agent => new BoardAgentResponse(agent.Id, agent.Name, agent.Mode))
                .ToListAsync());
    }

    private Task<List<BoardMemberResponse>> MembersAsync(int projectId)
    {
        var query =
            from member in db.ProjectMembers
            join user in db.Users on member.UserId equals user.Id
            where member.ProjectId == projectId
            orderby user.Id
            select new BoardMemberResponse(user.Id, user.DisplayName, member.Role);
        return query.ToListAsync();
    }

    private async Task<List<LatestReviewResponse>> LatestReviewsAsync(int projectId)
    {
        // 卡片離開核對結果送它去的階段後，那次結果就不再代表現況。
        var query =
            from item in db.WorkItems
            from run in db.AiRuns
            where item.ProjectId == projectId && run.WorkItemId == item.Id && run.ReviewJson != null
            orderby run.Id
            select new { item.StageId, run };
        return (await query.AsNoTracking().ToListAsync())
            .GroupBy(entry => entry.run.WorkItemId)
            .Select(group => group.Last())
            .Where(entry => entry.run.MovedToStageId == entry.StageId)
            .Select(entry => (entry.run, report: JsonSerializer.Deserialize<ReviewReport>(entry.run.ReviewJson!, ApiJson.Json)!))
            .Select(entry => new LatestReviewResponse(
                entry.run.WorkItemId, entry.run.Id, entry.report.Passed, entry.report.Findings.Count))
            .ToList();
    }

    private async Task<List<LatestRunResponse>> LatestRunsAsync(int projectId)
    {
        // 只看目前階段與目前內容版本，內容改過或卡片移走後，舊狀態就不再出現。
        var query =
            from item in db.WorkItems
            from run in db.AiRuns
            join agent in db.Agents on run.AgentId equals agent.Id
            where item.ProjectId == projectId && run.WorkItemId == item.Id &&
                run.StageId == item.StageId && run.ContentVersion == item.ContentVersion
            orderby run.Id
            select new { run, agent.Mode };
        return (await query.AsNoTracking().ToListAsync())
            .GroupBy(entry => entry.run.WorkItemId)
            .Select(group => ToLatestRun(group.Last().run, group.Last().Mode))
            .ToList();
    }

    private static LatestRunResponse ToLatestRun(AiRun run, AgentMode mode)
    {
        var proposal = run.ProposalJson is null
            ? null
            : JsonSerializer.Deserialize<Proposal>(run.ProposalJson, ApiJson.Json);
        return new(run.WorkItemId, run.Status, run.Id, mode, run.CreatedAt, run.ErrorCode, run.Provider,
            proposal?.Tasks.Count ?? 0, proposal?.Conflicts.Count ?? 0);
    }
}

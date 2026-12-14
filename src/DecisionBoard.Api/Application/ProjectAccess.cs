using DecisionBoard.Api.Domain;
using DecisionBoard.Api.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace DecisionBoard.Api.Application;

public class ProjectAccess(BoardDb db)
{
    public async Task Require(int projectId, int userId, Role minimum = Role.Viewer)
    {
        var member = await db.ProjectMembers.AsNoTracking().SingleOrDefaultAsync(m => m.ProjectId == projectId && m.UserId == userId);
        if (member is null) throw new DomainException("not_found", 404, "找不到資料");
        if (member.Role < minimum) throw new DomainException("forbidden", 403, "沒有操作權限");
    }
}

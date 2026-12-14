using System.Security.Claims;
using DecisionBoard.Api.Application;
using DecisionBoard.Api.Controllers.Contracts;
using DecisionBoard.Api.Domain;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace DecisionBoard.Api.Controllers;

[Authorize, ApiController, Route("api/projects/{projectId:int}")]
[ProducesResponseType(typeof(ProblemDetails), 400, "application/problem+json")]
[ProducesResponseType(typeof(ProblemDetails), 401, "application/problem+json")]
[ProducesResponseType(typeof(ProblemDetails), 403, "application/problem+json")]
[ProducesResponseType(typeof(ProblemDetails), 404, "application/problem+json")]
[ProducesResponseType(typeof(ProblemDetails), 409, "application/problem+json")]
[ProducesResponseType(typeof(ProblemDetails), 415, "application/problem+json")]
[ProducesResponseType(typeof(ProblemDetails), 500, "application/problem+json")]
public class SkillsController(ProjectAccess access, SkillService service) : ControllerBase
{
    private int UserId => int.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier)!);

    [HttpGet("skills"), EndpointSummary("列出專案的 Skill 設定")]
    [ProducesResponseType(typeof(List<SkillResponse>), 200, "application/json")]
    public async Task<List<SkillResponse>> ListAsync(int projectId)
    {
        await access.RequireAsync(projectId, UserId, Role.Owner);
        return await service.ListAsync(projectId);
    }

    [HttpPost("skills"), EndpointSummary("新增專案的 Skill")]
    [ProducesResponseType(typeof(SkillResponse), 200, "application/json")]
    public async Task<SkillResponse> CreateAsync(int projectId, SkillRequest request)
    {
        await access.RequireAsync(projectId, UserId, Role.Owner);
        return await service.SaveAsync(projectId, null, request);
    }

    [HttpPut("skills/{id:int}"), EndpointSummary("修改專案的 Skill")]
    [ProducesResponseType(typeof(SkillResponse), 200, "application/json")]
    public async Task<SkillResponse> EditAsync(int projectId, int id, SkillRequest request)
    {
        await access.RequireAsync(projectId, UserId, Role.Owner);
        return await service.SaveAsync(projectId, id, request);
    }

    [HttpDelete("skills/{id:int}"), EndpointSummary("刪除未使用的 Skill")]
    [ProducesResponseType(typeof(MessageResponse), 200, "application/json")]
    public async Task<MessageResponse> DeleteAsync(int projectId, int id)
    {
        await access.RequireAsync(projectId, UserId, Role.Owner);
        await service.DeleteAsync(projectId, id);
        return new("已刪除");
    }
}

using System.Security.Claims;
using DecisionBoard.Api.Application;
using DecisionBoard.Api.Controllers.Contracts;
using DecisionBoard.Api.Domain;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace DecisionBoard.Api.Controllers;

[Authorize, ApiController, Route("api/projects")]
public class ProjectsController(ProjectAccess access) : ControllerBase
{
    private int UserId => int.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier)!);

    [HttpGet, EndpointSummary("列出我參與的專案與角色")]
    [ProducesResponseType(typeof(List<ProjectResponse>), 200, "application/json")]
    [ProducesResponseType(typeof(ProblemDetails), 401, "application/problem+json")]
    [ProducesResponseType(typeof(ProblemDetails), 500, "application/problem+json")]
    public async Task<List<ProjectResponse>> ProjectsAsync() => await access.ProjectsAsync(UserId);

    [HttpGet("{projectId:int}/board"), EndpointSummary("取得專案看板、階段及可走路徑")]
    [ProducesResponseType(typeof(BoardResponse), 200, "application/json")]
    [ProducesResponseType(typeof(ProblemDetails), 401, "application/problem+json")]
    [ProducesResponseType(typeof(ProblemDetails), 403, "application/problem+json")]
    [ProducesResponseType(typeof(ProblemDetails), 404, "application/problem+json")]
    [ProducesResponseType(typeof(ProblemDetails), 500, "application/problem+json")]
    public async Task<BoardResponse> BoardAsync(int projectId)
    {
        await access.RequireAsync(projectId, UserId);
        return await access.BoardAsync(projectId);
    }
}

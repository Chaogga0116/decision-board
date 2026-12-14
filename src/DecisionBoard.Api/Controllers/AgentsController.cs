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
public class AgentsController(ProjectAccess access, AgentService service) : ControllerBase
{
    private int UserId => int.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier)!);

    [HttpGet("agents"), EndpointSummary("列出專案的 Agent 設定")]
    [ProducesResponseType(typeof(List<AgentResponse>), 200, "application/json")]
    public async Task<List<AgentResponse>> ListAsync(int projectId)
    {
        await access.RequireAsync(projectId, UserId, Role.Owner);
        return await service.ListAsync(projectId);
    }

    [HttpPost("agents"), EndpointSummary("新增專案的 Agent")]
    [ProducesResponseType(typeof(AgentResponse), 200, "application/json")]
    public async Task<AgentResponse> CreateAsync(int projectId, AgentRequest request)
    {
        await access.RequireAsync(projectId, UserId, Role.Owner);
        return await service.SaveAsync(projectId, null, request);
    }

    [HttpPut("agents/{id:int}"), EndpointSummary("修改專案的 Agent")]
    [ProducesResponseType(typeof(AgentResponse), 200, "application/json")]
    public async Task<AgentResponse> EditAsync(int projectId, int id, AgentRequest request)
    {
        await access.RequireAsync(projectId, UserId, Role.Owner);
        return await service.SaveAsync(projectId, id, request);
    }

    [HttpDelete("agents/{id:int}"), EndpointSummary("刪除未使用的 Agent")]
    [ProducesResponseType(typeof(MessageResponse), 200, "application/json")]
    public async Task<MessageResponse> DeleteAsync(int projectId, int id)
    {
        await access.RequireAsync(projectId, UserId, Role.Owner);
        await service.DeleteAsync(projectId, id);
        return new("已刪除");
    }
}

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
[ProducesResponseType(typeof(ProblemDetails), 422, "application/problem+json")]
public class WorkflowController(ProjectAccess access, WorkflowService service) : ControllerBase
{
    private int UserId => int.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier)!);

    [HttpGet("workflow"), EndpointSummary("讀取專案的完整流程與版本")]
    [ProducesResponseType(typeof(WorkflowResponse), 200, "application/json")]
    public async Task<WorkflowResponse> GetAsync(int projectId)
    {
        await access.RequireAsync(projectId, UserId, Role.Owner);
        return await service.GetAsync(projectId);
    }

    [HttpPut("workflow"), EndpointSummary("檢查並整份儲存專案流程")]
    [ProducesResponseType(typeof(WorkflowResponse), 200, "application/json")]
    public async Task<WorkflowResponse> SaveAsync(int projectId, WorkflowRequest request)
    {
        await access.RequireAsync(projectId, UserId, Role.Owner);
        return await service.SaveAsync(projectId, request);
    }
}

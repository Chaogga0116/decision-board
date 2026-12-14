using System.Security.Claims;
using DecisionBoard.Api.Application;
using DecisionBoard.Api.Controllers.Contracts;
using DecisionBoard.Api.Domain;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace DecisionBoard.Api.Controllers;

[Authorize, ApiController, Route("api/projects")]
public class AiRunsController(ProjectAccess access, AiRunService service, ApprovalService approvals) : ControllerBase
{
    private int UserId => int.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier)!);

    [HttpPost("{projectId:int}/work-items/{workItemId:int}/runs"), EndpointSummary("重新執行失敗或退回的建議工作")]
    [ProducesResponseType(typeof(AiRunResponse), 200, "application/json")]
    [ProducesResponseType(typeof(ProblemDetails), 400, "application/problem+json")]
    [ProducesResponseType(typeof(ProblemDetails), 401, "application/problem+json")]
    [ProducesResponseType(typeof(ProblemDetails), 403, "application/problem+json")]
    [ProducesResponseType(typeof(ProblemDetails), 404, "application/problem+json")]
    [ProducesResponseType(typeof(ProblemDetails), 409, "application/problem+json")]
    [ProducesResponseType(typeof(ProblemDetails), 415, "application/problem+json")]
    [ProducesResponseType(typeof(ProblemDetails), 500, "application/problem+json")]
    public async Task<AiRunResponse> RetryAsync(int projectId, int workItemId)
    {
        await access.RequireAsync(projectId, UserId, Role.Member);
        return AiRunResponse.From(await service.RetryAsync(projectId, workItemId));
    }

    [HttpGet("{projectId:int}/runs/{runId:int}"), EndpointSummary("取得建議工作狀態與內容")]
    [ProducesResponseType(typeof(AiRunResponse), 200, "application/json")]
    [ProducesResponseType(typeof(ProblemDetails), 401, "application/problem+json")]
    [ProducesResponseType(typeof(ProblemDetails), 403, "application/problem+json")]
    [ProducesResponseType(typeof(ProblemDetails), 404, "application/problem+json")]
    [ProducesResponseType(typeof(ProblemDetails), 500, "application/problem+json")]
    public async Task<AiRunResponse> GetRunAsync(int projectId, int runId)
    {
        await access.RequireAsync(projectId, UserId);
        return AiRunResponse.From(await service.GetRunAsync(projectId, runId));
    }

    [HttpPost("{projectId:int}/runs/{runId:int}/approve"), EndpointSummary("處理衝突並同意建議")]
    [ProducesResponseType(typeof(WorkItemResponse), 200, "application/json")]
    [ProducesResponseType(typeof(ProblemDetails), 400, "application/problem+json")]
    [ProducesResponseType(typeof(ProblemDetails), 401, "application/problem+json")]
    [ProducesResponseType(typeof(ProblemDetails), 403, "application/problem+json")]
    [ProducesResponseType(typeof(ProblemDetails), 404, "application/problem+json")]
    [ProducesResponseType(typeof(ProblemDetails), 409, "application/problem+json")]
    [ProducesResponseType(typeof(ProblemDetails), 415, "application/problem+json")]
    [ProducesResponseType(typeof(ProblemDetails), 422, "application/problem+json")]
    [ProducesResponseType(typeof(ProblemDetails), 500, "application/problem+json")]
    public async Task<WorkItemResponse> ApproveAsync(int projectId, int runId, ApproveRequest request)
    {
        await access.RequireAsync(projectId, UserId, Role.Owner);
        return WorkItemResponse.From(await approvals.ApproveAsync(projectId, runId, UserId, request.Version!.Value,
            request.Resolutions, request.Tasks));
    }

    [HttpPost("{projectId:int}/runs/{runId:int}/reject"), EndpointSummary("填寫原因並退回建議")]
    [ProducesResponseType(typeof(WorkItemResponse), 200, "application/json")]
    [ProducesResponseType(typeof(ProblemDetails), 400, "application/problem+json")]
    [ProducesResponseType(typeof(ProblemDetails), 401, "application/problem+json")]
    [ProducesResponseType(typeof(ProblemDetails), 403, "application/problem+json")]
    [ProducesResponseType(typeof(ProblemDetails), 404, "application/problem+json")]
    [ProducesResponseType(typeof(ProblemDetails), 409, "application/problem+json")]
    [ProducesResponseType(typeof(ProblemDetails), 415, "application/problem+json")]
    [ProducesResponseType(typeof(ProblemDetails), 500, "application/problem+json")]
    public async Task<WorkItemResponse> RejectAsync(int projectId, int runId, RejectRequest request)
    {
        await access.RequireAsync(projectId, UserId, Role.Owner);
        return WorkItemResponse.From(await approvals.RejectAsync(projectId, runId, UserId, request.Version!.Value,
            request.Note));
    }
}

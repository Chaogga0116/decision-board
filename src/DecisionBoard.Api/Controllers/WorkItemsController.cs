using System.Security.Claims;
using DecisionBoard.Api.Application;
using DecisionBoard.Api.Controllers.Contracts;
using DecisionBoard.Api.Domain;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace DecisionBoard.Api.Controllers;

[Authorize, ApiController, Route("api/projects")]
public class WorkItemsController(ProjectAccess access, WorkItemService service) : ControllerBase
{
    private int UserId => int.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier)!);

    [HttpPost("{projectId:int}/work-items"), EndpointSummary("從起點建立卡片")]
    [ProducesResponseType(typeof(WorkItemResponse), 200, "application/json")]
    [ProducesResponseType(typeof(ProblemDetails), 400, "application/problem+json")]
    [ProducesResponseType(typeof(ProblemDetails), 401, "application/problem+json")]
    [ProducesResponseType(typeof(ProblemDetails), 403, "application/problem+json")]
    [ProducesResponseType(typeof(ProblemDetails), 404, "application/problem+json")]
    [ProducesResponseType(typeof(ProblemDetails), 409, "application/problem+json")]
    [ProducesResponseType(typeof(ProblemDetails), 415, "application/problem+json")]
    [ProducesResponseType(typeof(ProblemDetails), 500, "application/problem+json")]
    public async Task<WorkItemResponse> CreateAsync(int projectId, CreateRequest request)
    {
        await access.RequireAsync(projectId, UserId, Role.Member);
        return WorkItemResponse.From(await service.CreateAsync(projectId, UserId, request.Kind!.Value,
            request.Title, request.Description, request.ParentId));
    }

    [HttpGet("{projectId:int}/work-items/{workItemId:int}"), EndpointSummary("取得卡片、建議與子工作")]
    [ProducesResponseType(typeof(WorkItemDetailResponse), 200, "application/json")]
    [ProducesResponseType(typeof(ProblemDetails), 401, "application/problem+json")]
    [ProducesResponseType(typeof(ProblemDetails), 403, "application/problem+json")]
    [ProducesResponseType(typeof(ProblemDetails), 404, "application/problem+json")]
    [ProducesResponseType(typeof(ProblemDetails), 500, "application/problem+json")]
    public async Task<WorkItemDetailResponse> DetailAsync(int projectId, int workItemId)
    {
        await access.RequireAsync(projectId, UserId);
        return await service.DetailAsync(projectId, workItemId);
    }

    [HttpPatch("{projectId:int}/work-items/{workItemId:int}"), EndpointSummary("修改卡片標題與描述")]
    [ProducesResponseType(typeof(WorkItemResponse), 200, "application/json")]
    [ProducesResponseType(typeof(ProblemDetails), 400, "application/problem+json")]
    [ProducesResponseType(typeof(ProblemDetails), 401, "application/problem+json")]
    [ProducesResponseType(typeof(ProblemDetails), 403, "application/problem+json")]
    [ProducesResponseType(typeof(ProblemDetails), 404, "application/problem+json")]
    [ProducesResponseType(typeof(ProblemDetails), 409, "application/problem+json")]
    [ProducesResponseType(typeof(ProblemDetails), 415, "application/problem+json")]
    [ProducesResponseType(typeof(ProblemDetails), 500, "application/problem+json")]
    public async Task<WorkItemResponse> EditAsync(int projectId, int workItemId, EditRequest request)
    {
        await access.RequireAsync(projectId, UserId, Role.Member);
        return WorkItemResponse.From(await service.EditAsync(
            projectId, workItemId, request.Version!.Value, request.Title,
            request.Description));
    }

    [HttpPost("{projectId:int}/work-items/{workItemId:int}/move"), EndpointSummary("依允許的路徑移動卡片")]
    [ProducesResponseType(typeof(WorkItemResponse), 200, "application/json")]
    [ProducesResponseType(typeof(ProblemDetails), 400, "application/problem+json")]
    [ProducesResponseType(typeof(ProblemDetails), 401, "application/problem+json")]
    [ProducesResponseType(typeof(ProblemDetails), 403, "application/problem+json")]
    [ProducesResponseType(typeof(ProblemDetails), 404, "application/problem+json")]
    [ProducesResponseType(typeof(ProblemDetails), 409, "application/problem+json")]
    [ProducesResponseType(typeof(ProblemDetails), 415, "application/problem+json")]
    [ProducesResponseType(typeof(ProblemDetails), 500, "application/problem+json")]
    public async Task<WorkItemResponse> MoveAsync(int projectId, int workItemId, MoveRequest request)
    {
        await access.RequireAsync(projectId, UserId, Role.Member);
        return WorkItemResponse.From(await service.MoveAsync(projectId, workItemId, request.Version!.Value,
            request.ToStageId!.Value, new(request.AssigneeId, request.SplitTasks, request.Note)));
    }
}

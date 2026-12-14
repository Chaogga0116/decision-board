using System.Security.Claims;
using DecisionBoard.Api.Application;
using DecisionBoard.Api.Controllers.Contracts;
using DecisionBoard.Api.Domain;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace DecisionBoard.Api.Controllers;

[Authorize, ApiController, Route("api/projects")]
[ProducesResponseType(typeof(ProblemDetails), 422, "application/problem+json")]
public class KnowledgeController(ProjectAccess access, AskService service, KnowledgeService knowledge) : ControllerBase
{
    private int UserId => int.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier)!);

    [HttpGet("{projectId:int}/knowledge/gaps"), EndpointSummary("列出尚未結案的待補知識")]
    [ProducesResponseType(typeof(List<KnowledgeGapResponse>), 200, "application/json")]
    [ProducesResponseType(typeof(ProblemDetails), 401, "application/problem+json")]
    [ProducesResponseType(typeof(ProblemDetails), 404, "application/problem+json")]
    [ProducesResponseType(typeof(ProblemDetails), 500, "application/problem+json")]
    public async Task<List<KnowledgeGapResponse>> GapsAsync(int projectId)
    {
        await access.RequireAsync(projectId, UserId);
        return await knowledge.GapsAsync(projectId);
    }

    [HttpPost("{projectId:int}/knowledge"), EndpointSummary("補上決定並結案相同的未答問題")]
    [ProducesResponseType(typeof(KnowledgeEntryResponse), 200, "application/json")]
    [ProducesResponseType(typeof(ProblemDetails), 400, "application/problem+json")]
    [ProducesResponseType(typeof(ProblemDetails), 401, "application/problem+json")]
    [ProducesResponseType(typeof(ProblemDetails), 403, "application/problem+json")]
    [ProducesResponseType(typeof(ProblemDetails), 404, "application/problem+json")]
    [ProducesResponseType(typeof(ProblemDetails), 415, "application/problem+json")]
    [ProducesResponseType(typeof(ProblemDetails), 500, "application/problem+json")]
    public async Task<KnowledgeEntryResponse> CreateAsync(int projectId, KnowledgeRequest request)
    {
        await access.RequireAsync(projectId, UserId, Role.Owner);
        return await knowledge.CreateAsync(projectId, UserId, request);
    }

    [HttpGet("{projectId:int}/knowledge"), EndpointSummary("列出決定與取代關係")]
    [ProducesResponseType(typeof(List<KnowledgeEntryResponse>), 200, "application/json")]
    [ProducesResponseType(typeof(ProblemDetails), 401, "application/problem+json")]
    [ProducesResponseType(typeof(ProblemDetails), 403, "application/problem+json")]
    [ProducesResponseType(typeof(ProblemDetails), 404, "application/problem+json")]
    [ProducesResponseType(typeof(ProblemDetails), 500, "application/problem+json")]
    public async Task<List<KnowledgeEntryResponse>> KnowledgeAsync(int projectId)
    {
        await access.RequireAsync(projectId, UserId);
        return await service.KnowledgeAsync(projectId);
    }

    [HttpPost("{projectId:int}/ask"), EnableRateLimiting("ask"), EndpointSummary("依本專案決定回答並附出處")]
    [ProducesResponseType(typeof(AskResponse), 200, "application/json")]
    [ProducesResponseType(typeof(ProblemDetails), 400, "application/problem+json")]
    [ProducesResponseType(typeof(ProblemDetails), 401, "application/problem+json")]
    [ProducesResponseType(typeof(ProblemDetails), 403, "application/problem+json")]
    [ProducesResponseType(typeof(ProblemDetails), 404, "application/problem+json")]
    [ProducesResponseType(typeof(ProblemDetails), 415, "application/problem+json")]
    [ProducesResponseType(typeof(ProblemDetails), 429, "application/problem+json")]
    [ProducesResponseType(typeof(ProblemDetails), 500, "application/problem+json")]
    [ProducesResponseType(typeof(ProblemDetails), 502, "application/problem+json")]
    public async Task<AskResponse> AskAsync(int projectId, AskRequest request)
    {
        await access.RequireAsync(projectId, UserId);
        return await service.AskAsync(projectId, UserId, request.Question, HttpContext.RequestAborted);
    }
}

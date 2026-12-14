using System.Security.Claims;
using DecisionBoard.Api.Application;
using DecisionBoard.Api.Controllers.Contracts;
using DecisionBoard.Api.Domain;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace DecisionBoard.Api.Controllers;

// 提供管理者專用的憑證管理與連線測試，成員資格一律先於資料操作檢查。
[Authorize, ApiController, Route("api/projects/{projectId:int}/ai-credential")]
[ProducesResponseType(typeof(ProblemDetails), 400, "application/problem+json")]
[ProducesResponseType(typeof(ProblemDetails), 401, "application/problem+json")]
[ProducesResponseType(typeof(ProblemDetails), 403, "application/problem+json")]
[ProducesResponseType(typeof(ProblemDetails), 404, "application/problem+json")]
[ProducesResponseType(typeof(ProblemDetails), 409, "application/problem+json")]
[ProducesResponseType(typeof(ProblemDetails), 415, "application/problem+json")]
[ProducesResponseType(typeof(ProblemDetails), 429, "application/problem+json")]
[ProducesResponseType(typeof(ProblemDetails), 500, "application/problem+json")]
public class AiCredentialController(ProjectAccess access, AiCredentialService service) : ControllerBase
{
    private int UserId => int.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier)!);

    [HttpGet, EndpointSummary("讀取 AI 憑證摘要與可用模型")]
    [ProducesResponseType(typeof(AiCredentialResponse), 200, "application/json")]
    public async Task<AiCredentialResponse> GetAsync(int projectId)
    {
        await access.RequireAsync(projectId, UserId, Role.Owner);
        return await service.GetAsync(projectId);
    }

    [HttpPut, EndpointSummary("新增或更換專案的 AI 金鑰與模型")]
    [ProducesResponseType(typeof(AiCredentialResponse), 200, "application/json")]
    public async Task<AiCredentialResponse> PutAsync(int projectId, AiCredentialRequest request)
    {
        await access.RequireAsync(projectId, UserId, Role.Owner);
        return await service.PutAsync(projectId, UserId, request);
    }

    [HttpDelete, EndpointSummary("刪除 AI 憑證並回到示範模式")]
    [ProducesResponseType(typeof(MessageResponse), 200, "application/json")]
    public async Task<MessageResponse> DeleteAsync(int projectId)
    {
        await access.RequireAsync(projectId, UserId, Role.Owner);
        await service.DeleteAsync(projectId, UserId);
        return new("已刪除");
    }

    [HttpPost("test"), EnableRateLimiting("ask"), EndpointSummary("以模型查詢測試已保存的金鑰，不消耗 token")]
    [ProducesResponseType(typeof(AiCredentialTestResponse), 200, "application/json")]
    public async Task<AiCredentialTestResponse> TestAsync(int projectId)
    {
        await access.RequireAsync(projectId, UserId, Role.Owner);
        return await service.TestAsync(projectId, HttpContext.RequestAborted);
    }
}

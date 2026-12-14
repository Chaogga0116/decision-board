using DecisionBoard.Api.Application;
using DecisionBoard.Api.Controllers.Contracts;
using System.ComponentModel;
using System.Security.Claims;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace DecisionBoard.Api.Controllers;

[ApiController, Route("api/auth")]
public class AuthController(AuthService service) : ControllerBase
{
    [HttpPost("login"), EnableRateLimiting("login"), EndpointSummary("登入示範帳號"), Description("使用帳號密碼取得八小時有效的登入 Cookie。")]
    [ProducesResponseType(typeof(UserResponse), 200, "application/json")]
    [ProducesResponseType(typeof(ProblemDetails), 400, "application/problem+json")]
    [ProducesResponseType(typeof(ProblemDetails), 401, "application/problem+json")]
    [ProducesResponseType(typeof(ProblemDetails), 415, "application/problem+json")]
    [ProducesResponseType(typeof(ProblemDetails), 429, "application/problem+json")]
    [ProducesResponseType(typeof(ProblemDetails), 500, "application/problem+json")]
    public async Task<UserResponse> LoginAsync(LoginRequest request)
    {
        var user = await service.AuthenticateAsync(request.UserName, request.Password);
        var claims = new[]
        {
            new Claim(ClaimTypes.NameIdentifier, user.Id.ToString()),
            new Claim(ClaimTypes.Name, user.DisplayName)
        };
        var identity = new ClaimsIdentity(claims, CookieAuthenticationDefaults.AuthenticationScheme);
        await HttpContext.SignInAsync(
            CookieAuthenticationDefaults.AuthenticationScheme, new ClaimsPrincipal(identity));
        return user;
    }

    [Authorize, HttpPost("logout"), EndpointSummary("登出")]
    [ProducesResponseType(typeof(MessageResponse), 200, "application/json")]
    [ProducesResponseType(typeof(ProblemDetails), 401, "application/problem+json")]
    [ProducesResponseType(typeof(ProblemDetails), 500, "application/problem+json")]
    [ProducesResponseType(typeof(ProblemDetails), 415, "application/problem+json")]
    public async Task<MessageResponse> LogoutAsync()
    {
        await HttpContext.SignOutAsync();
        return new("已登出");
    }

    [Authorize, HttpGet("me"), EndpointSummary("取得目前登入者")]
    [ProducesResponseType(typeof(UserResponse), 200, "application/json")]
    [ProducesResponseType(typeof(ProblemDetails), 401, "application/problem+json")]
    [ProducesResponseType(typeof(ProblemDetails), 500, "application/problem+json")]
    public async Task<UserResponse> MeAsync()
    {
        var userId = int.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier)!);
        return await service.MeAsync(userId);
    }
}

using System.ComponentModel;
using System.ComponentModel.DataAnnotations;
using System.Security.Claims;
using System.Security.Cryptography;
using DecisionBoard.Api.Domain;
using DecisionBoard.Api.Infrastructure;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;

namespace DecisionBoard.Api.Controllers;

public record LoginRequest([Required] string UserName, [Required] string Password);
public class LoginPassword(PasswordHasher<User> hasher)
{
    public string DummyHash { get; } = hasher.HashPassword(new User(), Convert.ToHexString(RandomNumberGenerator.GetBytes(16)));
}
[ApiController, Route("api/auth")]
public class AuthController(BoardDb db, PasswordHasher<User> hasher, LoginPassword password) : ControllerBase
{
    [HttpPost("login"), EnableRateLimiting("login"), EndpointSummary("登入示範帳號"), Description("使用帳號密碼取得八小時有效的登入 Cookie。")]
    public async Task<object> Login(LoginRequest request)
    {
        var user = await db.Users.SingleOrDefaultAsync(u => u.UserName == request.UserName);
        var result = hasher.VerifyHashedPassword(user ?? new User(), user?.PasswordHash ?? password.DummyHash, request.Password);
        if (user is null || result == PasswordVerificationResult.Failed) throw new DomainException("invalid_credentials", 401, "帳號或密碼錯誤");
        await HttpContext.SignInAsync(CookieAuthenticationDefaults.AuthenticationScheme,
            new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.NameIdentifier, user.Id.ToString()), new Claim(ClaimTypes.Name, user.DisplayName)], CookieAuthenticationDefaults.AuthenticationScheme)));
        return new { user.Id, user.UserName, user.DisplayName };
    }
    [Authorize, HttpPost("logout"), EndpointSummary("登出")]
    public async Task<object> Logout() { await HttpContext.SignOutAsync(); return new { message = "已登出" }; }
    [Authorize, HttpGet("me"), EndpointSummary("取得目前登入者")]
    public async Task<object> Me()
    {
        var id = int.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier)!);
        return await db.Users.Where(u => u.Id == id).Select(u => new { u.Id, u.UserName, u.DisplayName }).SingleAsync();
    }
}

using System.Security.Claims;
using System.Text.Json.Serialization;
using System.Threading.RateLimiting;
using DecisionBoard.Api.Application;
using DecisionBoard.Api.Controllers;
using DecisionBoard.Api.Domain;
using DecisionBoard.Api.Infrastructure;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

var builder = WebApplication.CreateBuilder(args);
builder.Services.AddControllers().AddJsonOptions(o => o.JsonSerializerOptions.Converters.Add(new JsonStringEnumConverter()));
builder.Services.Configure<ApiBehaviorOptions>(o => o.InvalidModelStateResponseFactory = _ => new ObjectResult(ApiErrors.Problem(400, "validation_failed", "請檢查必填欄位與格式")) { StatusCode = 400, ContentTypes = { "application/problem+json" } });
builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen(o => o.SwaggerDoc("v1", new() { Title = "來龍去脈決定看板", Version = "v1", Description = "示範模式：登入、專案看板、需求建議同意及附出處的問答。" }));
builder.Services.AddDbContext<BoardDb>((services, options) =>
{
    var config = services.GetRequiredService<IConfiguration>();
    var path = Path.GetFullPath(config["Database:Path"] ?? Path.Combine(builder.Environment.ContentRootPath, "data", "decision-board.db"));
    Directory.CreateDirectory(Path.GetDirectoryName(path)!);
    options.UseSqlite(new Microsoft.Data.Sqlite.SqliteConnectionStringBuilder { DataSource = path, Pooling = false }.ToString());
});
builder.Services.AddScoped<ProjectAccess>();
builder.Services.AddScoped<BoardService>();
builder.Services.AddScoped<Retrieval>();
builder.Services.AddSingleton<PasswordHasher<User>>();
builder.Services.AddSingleton<LoginPassword>();
builder.Services.AddSingleton<RunQueue>();
builder.Services.AddSingleton<IAiProvider, DemoAiProvider>();
builder.Services.AddHostedService<AiRunWorker>();
builder.Services.AddExceptionHandler<ApiExceptionHandler>();
builder.Services.AddProblemDetails();
builder.Services.AddAuthentication(CookieAuthenticationDefaults.AuthenticationScheme).AddCookie(o =>
{
    o.Cookie.HttpOnly = true;
    o.Cookie.SameSite = SameSiteMode.Strict;
    o.Cookie.SecurePolicy = CookieSecurePolicy.SameAsRequest;
    o.ExpireTimeSpan = TimeSpan.FromHours(8);
    o.SlidingExpiration = false;
    o.Events.OnRedirectToLogin = c => ApiErrors.Write(c.HttpContext, 401, "unauthorized", "請先登入");
    o.Events.OnRedirectToAccessDenied = c => ApiErrors.Write(c.HttpContext, 403, "forbidden", "沒有操作權限");
});
builder.Services.AddAuthorization();
builder.Services.AddRateLimiter(o =>
{
    o.OnRejected = (c, _) => new ValueTask(ApiErrors.Write(c.HttpContext, 429, "rate_limited", "請求過於頻繁，請稍後再試"));
    o.AddPolicy("login", c => RateLimitPartition.GetFixedWindowLimiter(c.Connection.RemoteIpAddress?.ToString() ?? "unknown", _ => new() {
        PermitLimit = c.RequestServices.GetRequiredService<IConfiguration>().GetValue("RateLimits:Login", 10), Window = TimeSpan.FromMinutes(1), QueueLimit = 0 }));
    o.AddPolicy("ask", c => RateLimitPartition.GetFixedWindowLimiter(c.User.FindFirstValue(ClaimTypes.NameIdentifier) ?? "anonymous", _ => new() {
        PermitLimit = c.RequestServices.GetRequiredService<IConfiguration>().GetValue("RateLimits:Ask", 20), Window = TimeSpan.FromMinutes(1), QueueLimit = 0 }));
});
var app = builder.Build();
using (var scope = app.Services.CreateScope()) await Seed.Initialize(scope.ServiceProvider.GetRequiredService<BoardDb>(), app.Configuration);
app.UseExceptionHandler();
app.UseSwagger();
app.UseSwaggerUI();
app.UseAuthentication();
app.UseAuthorization();
app.Use(async (context, next) =>
{
    if ((HttpMethods.IsPost(context.Request.Method) || HttpMethods.IsPatch(context.Request.Method)) && !context.Request.HasJsonContentType())
        await ApiErrors.Write(context, 415, "validation_failed", "寫入請求必須使用 JSON");
    else await next(context);
});
app.UseRateLimiter();
app.MapControllers();
app.Run();
public partial class Program;

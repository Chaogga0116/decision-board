using System.Security.Claims;
using System.Text.Json.Serialization;
using System.Threading.RateLimiting;
using DecisionBoard.Api.Application;
using DecisionBoard.Api.Controllers;
using DecisionBoard.Api.Domain;
using DecisionBoard.Api.Infrastructure;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.DataProtection.KeyManagement;
using Microsoft.AspNetCore.DataProtection.Repositories;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

var builder = WebApplication.CreateBuilder(args);
var defaultPath = Path.Combine(builder.Environment.ContentRootPath, "data", "decision-board.db");
var protection = builder.Services.AddDataProtection().SetApplicationName("DecisionBoard");
builder.Services.AddOptions<KeyManagementOptions>().Configure<IConfiguration, ILoggerFactory>(
    (options, config, loggerFactory) =>
    {
        var path = Path.GetFullPath(config["Database:Path"] ?? defaultPath);
        var directory = new DirectoryInfo(Path.Combine(Path.GetDirectoryName(path)!, "keys"));
        options.XmlRepository = new FileSystemXmlRepository(directory, loggerFactory);
    });
if (OperatingSystem.IsWindows()) protection.ProtectKeysWithDpapi();
builder.Services.AddControllers().AddJsonOptions(options =>
    options.JsonSerializerOptions.Converters.Add(new JsonStringEnumConverter()));
builder.Services.Configure<ApiBehaviorOptions>(options => options.InvalidModelStateResponseFactory = _ =>
    new ObjectResult(ApiErrors.Problem(400, ErrorCodes.ValidationFailed, "請檢查必填欄位與格式"))
    {
        StatusCode = 400,
        ContentTypes = { "application/problem+json" }
    });
builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen(options => options.SwaggerDoc("v1", new()
{
    Title = "DecisionBoard 專案看板",
    Version = "v1",
    Description = "登入、專案看板、AI 憑證設定、需求建議同意及附出處的問答。"
}));
builder.Services.AddDbContext<BoardDb>((services, options) =>
{
    var config = services.GetRequiredService<IConfiguration>();
    var path = Path.GetFullPath(config["Database:Path"] ?? defaultPath);
    Directory.CreateDirectory(Path.GetDirectoryName(path)!);
    var connection = new Microsoft.Data.Sqlite.SqliteConnectionStringBuilder { DataSource = path, Pooling = false };
    options.UseSqlite(connection.ToString());
});
builder.Services.AddScoped<ProjectAccess>();
builder.Services.AddScoped<WorkItemService>();
builder.Services.AddScoped<AiRunService>();
builder.Services.AddScoped<ApprovalService>();
builder.Services.AddScoped<AskService>();
builder.Services.AddScoped<AuthService>();
builder.Services.AddScoped<Retrieval>();
builder.Services.AddScoped<WorkflowService>();
builder.Services.AddScoped<AgentService>();
builder.Services.AddScoped<ReviewService>();
builder.Services.AddScoped<SkillService>();
builder.Services.AddScoped<KnowledgeService>();
builder.Services.AddOptions<AiOptions>().Configure<IConfiguration>((options, config) =>
{
    options.Models = config.GetSection("Ai:Models").Get<string[]>() ?? options.Models;
    options.TimeoutSeconds = config.GetValue("Ai:TimeoutSeconds", 120);
});
builder.Services.AddSingleton(new HttpClient { Timeout = Timeout.InfiniteTimeSpan });
builder.Services.AddScoped<AiCredentialService>();
builder.Services.AddScoped<AiProviderResolver>();
builder.Services.AddSingleton<PasswordHasher<User>>();
builder.Services.AddSingleton<LoginPassword>();
builder.Services.AddSingleton<RunQueue>();
builder.Services.AddSingleton<IAiProvider, DemoAiProvider>();
builder.Services.AddHostedService<AiRunWorker>();
builder.Services.AddExceptionHandler<ApiExceptionHandler>();
builder.Services.AddProblemDetails();
builder.Services.AddAuthentication(CookieAuthenticationDefaults.AuthenticationScheme).AddCookie(options =>
{
    options.Cookie.HttpOnly = true;
    options.Cookie.SameSite = SameSiteMode.Strict;
    options.Cookie.SecurePolicy = CookieSecurePolicy.SameAsRequest;
    options.ExpireTimeSpan = TimeSpan.FromHours(8);
    options.SlidingExpiration = false;
    options.Events.OnRedirectToLogin = context =>
        ApiErrors.WriteAsync(context.HttpContext, 401, ErrorCodes.Unauthorized, "請先登入");
    options.Events.OnRedirectToAccessDenied = context =>
        ApiErrors.WriteAsync(context.HttpContext, 403, ErrorCodes.Forbidden, "沒有操作權限");
});
builder.Services.AddAuthorization();
builder.Services.AddRateLimiter(options =>
{
    options.OnRejected = (context, _) => new ValueTask(ApiErrors.WriteAsync(
        context.HttpContext, 429, ErrorCodes.RateLimited, "請求過於頻繁，請稍後再試"));
    options.AddPolicy("login", context => RateLimitPartition.GetFixedWindowLimiter(
        context.Connection.RemoteIpAddress?.ToString() ?? "unknown", _ => new()
        {
            PermitLimit = context.RequestServices.GetRequiredService<IConfiguration>().GetValue("RateLimits:Login", 10),
            Window = TimeSpan.FromMinutes(1),
            QueueLimit = 0
        }));
    options.AddPolicy("ask", context => RateLimitPartition.GetFixedWindowLimiter(
        context.User.FindFirstValue(ClaimTypes.NameIdentifier) ?? "anonymous", _ => new()
        {
            PermitLimit = context.RequestServices.GetRequiredService<IConfiguration>().GetValue("RateLimits:Ask", 20),
            Window = TimeSpan.FromMinutes(1),
            QueueLimit = 0
        }));
});
var app = builder.Build();
using (var scope = app.Services.CreateScope())
    await Seed.InitializeAsync(scope.ServiceProvider.GetRequiredService<BoardDb>(), app.Configuration);
app.UseExceptionHandler();
app.UseSwagger();
app.UseSwaggerUI();
// 畫面建置在 wwwroot：只提供靜態檔與首頁，不做萬用回退，所以找不到的 /api 路徑仍照原樣回 404。
app.UseDefaultFiles();
app.UseStaticFiles(new StaticFileOptions
{
    // 首頁每次都先問有沒有新版；其他檔案檔名帶雜湊，換版就換名。
    OnPrepareResponse = context =>
    {
        if (context.File.Name == "index.html") context.Context.Response.Headers.CacheControl = "no-cache";
    }
});
app.UseAuthentication();
app.UseAuthorization();
app.Use(async (context, next) =>
{
    var hasBody = context.Features.Get<IHttpRequestBodyDetectionFeature>()?.CanHaveBody ??
        context.Request.ContentLength > 0;
    if ((HttpMethods.IsPost(context.Request.Method) || HttpMethods.IsPatch(context.Request.Method) ||
         HttpMethods.IsPut(context.Request.Method)) &&
        hasBody && !context.Request.HasJsonContentType())
        await ApiErrors.WriteAsync(context, 415, ErrorCodes.ValidationFailed, "寫入請求必須使用 JSON");
    else await next(context);
});
app.UseRateLimiter();
app.MapControllers();
// 找不到的 /api 路徑一律回 problem+json，不會落到首頁。
app.MapFallback("/api/{**path}", context => ApiErrors.WriteAsync(context, 404, ErrorCodes.NotFound, "找不到資料"));
app.Run();

public partial class Program;

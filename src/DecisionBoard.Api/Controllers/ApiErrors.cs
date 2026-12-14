using DecisionBoard.Api.Domain;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace DecisionBoard.Api.Controllers;

public static class ApiErrors
{
    public static ProblemDetails Problem(int status, string code, string title, object? extra = null)
    {
        var problem = new ProblemDetails { Status = status, Title = title };
        problem.Extensions["code"] = code;
        if (extra is not null) foreach (var property in extra.GetType().GetProperties()) problem.Extensions[property.Name] = property.GetValue(extra);
        return problem;
    }
    public static Task Write(HttpContext context, int status, string code, string title, object? extra = null)
    {
        context.Response.StatusCode = status;
        return context.Response.WriteAsJsonAsync(Problem(status, code, title, extra), options: null, contentType: "application/problem+json");
    }
}
public class ApiExceptionHandler : IExceptionHandler
{
    public async ValueTask<bool> TryHandleAsync(HttpContext context, Exception exception, CancellationToken cancellationToken)
    {
        if (exception is DomainException e) await ApiErrors.Write(context, e.Status, e.Code, e.Message, e.Extra);
        else if (exception is DbUpdateConcurrencyException) await ApiErrors.Write(context, 409, "version_conflict", "卡片已被修改，請重新讀取");
        else await ApiErrors.Write(context, 500, "internal_error", "系統暫時無法處理請求");
        return true;
    }
}

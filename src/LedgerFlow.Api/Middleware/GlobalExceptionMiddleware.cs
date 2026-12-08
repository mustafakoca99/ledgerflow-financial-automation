using System.Net;
using System.Text.Json;
using LedgerFlow.Shared.Domain;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace LedgerFlow.Api.Middleware;

public sealed class GlobalExceptionMiddleware(RequestDelegate next, ILogger<GlobalExceptionMiddleware> logger)
{
    public async Task InvokeAsync(HttpContext context)
    {
        try
        {
            await next(context);
        }
        catch (Exception ex)
        {
            await HandleExceptionAsync(context, ex);
        }
    }

    private async Task HandleExceptionAsync(HttpContext context, Exception exception)
    {
        var (statusCode, title, errorCode) = exception switch
        {
            ValidationException ve => (HttpStatusCode.BadRequest, "Validation Failed", ve.Code),
            NotFoundException nfe => (HttpStatusCode.NotFound, "Resource Not Found", nfe.Code),
            ForbiddenException fe => (HttpStatusCode.Forbidden, "Access Denied", fe.Code),
            ConflictException ce => (HttpStatusCode.Conflict, "Conflict", ce.Code),
            DbUpdateConcurrencyException => (HttpStatusCode.Conflict, "Optimistic Concurrency Conflict", "CONCURRENCY_CONFLICT"),
            DomainException de => (HttpStatusCode.UnprocessableEntity, "Business Rule Violation", de.Code),
            _ => (HttpStatusCode.InternalServerError, "Internal Server Error", "INTERNAL_ERROR")
        };

        if (statusCode == HttpStatusCode.InternalServerError)
            logger.LogError(exception, "Unhandled exception on {Method} {Path}", context.Request.Method, context.Request.Path);
        else
            logger.LogWarning("Domain/HTTP {StatusCode} ({ErrorCode}) on {Method} {Path}: {Message}",
                (int)statusCode, errorCode, context.Request.Method, context.Request.Path, exception.Message);

        var problem = new ProblemDetails
        {
            Status = (int)statusCode,
            Title = title,
            Detail = statusCode == HttpStatusCode.InternalServerError
                ? "An unexpected error occurred. Check correlation ID in server logs."
                : exception.Message,
            Instance = context.Request.Path
        };

        problem.Extensions["errorCode"] = errorCode;
        problem.Extensions["correlationId"] = context.TraceIdentifier;

        if (exception is ValidationException valEx && valEx.Errors.Count > 0)
            problem.Extensions["errors"] = valEx.Errors;

        context.Response.StatusCode = (int)statusCode;
        context.Response.ContentType = "application/problem+json";
        await context.Response.WriteAsync(JsonSerializer.Serialize(problem));
    }
}

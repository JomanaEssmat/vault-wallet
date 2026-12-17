using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Vault.Api.ErrorHandling;

/// <summary>
/// Last line of defence. Turns any exception that escapes an endpoint into a safe
/// RFC 9457 Problem Details response: the full exception goes to the logs, and the client
/// gets a generic message plus a traceId. Stack traces and SQL are never sent to clients.
/// </summary>
internal sealed partial class GlobalExceptionHandler(
    IProblemDetailsService problemDetailsService,
    ILogger<GlobalExceptionHandler> logger) : IExceptionHandler
{
    public async ValueTask<bool> TryHandleAsync(
        HttpContext httpContext,
        Exception exception,
        CancellationToken cancellationToken)
    {
        var (status, title) = Classify(httpContext, exception);
        var method = httpContext.Request.Method;
        var path = httpContext.Request.Path.Value;

        if (status >= StatusCodes.Status500InternalServerError)
        {
            LogUnhandled(logger, exception, method, path);
        }
        else
        {
            LogHandled(logger, exception.GetType().Name, status, method, path);
        }

        httpContext.Response.StatusCode = status;
        return await problemDetailsService.TryWriteAsync(new ProblemDetailsContext
        {
            HttpContext = httpContext,
            ProblemDetails = new ProblemDetails { Status = status, Title = title },
        });
    }

    private static (int Status, string Title) Classify(HttpContext httpContext, Exception exception) =>
        exception switch
        {
            BadHttpRequestException bad =>
                (bad.StatusCode, "The request was malformed."),
            DbUpdateConcurrencyException =>
                (StatusCodes.Status409Conflict, "The resource was changed by another request. Please retry."),
            DbUpdateException { InnerException: PostgresException { SqlState: PostgresErrorCodes.UniqueViolation } } =>
                (StatusCodes.Status409Conflict, "The resource already exists."),
            OperationCanceledException when httpContext.RequestAborted.IsCancellationRequested =>
                (StatusCodes.Status499ClientClosedRequest, "The client closed the request."),
            _ =>
                (StatusCodes.Status500InternalServerError, "An unexpected error occurred."),
        };

    [LoggerMessage(Level = LogLevel.Error, Message = "Unhandled exception while processing {Method} {Path}")]
    private static partial void LogUnhandled(ILogger logger, Exception exception, string method, string? path);

    [LoggerMessage(Level = LogLevel.Warning, Message = "{ExceptionType} mapped to {StatusCode} for {Method} {Path}")]
    private static partial void LogHandled(ILogger logger, string exceptionType, int statusCode, string method, string? path);
}

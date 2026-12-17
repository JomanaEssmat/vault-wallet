using System.Diagnostics;

namespace Vault.Api.ErrorHandling;

/// <summary>Adds the same correlation fields to every Problem Details response the API produces.</summary>
internal static class ProblemDetailsEnricher
{
    public static void Enrich(ProblemDetailsContext context)
    {
        var http = context.HttpContext;
        context.ProblemDetails.Instance ??= $"{http.Request.Method} {http.Request.Path}";

        // The raw W3C trace id. A user can send it to support, and pasting it into the
        // tracing dashboard shows every log line, SQL query and span for that request.
        context.ProblemDetails.Extensions["traceId"] = Activity.Current?.TraceId.ToString() ?? http.TraceIdentifier;
    }
}

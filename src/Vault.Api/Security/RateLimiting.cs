using System.Globalization;
using System.Security.Claims;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.JsonWebTokens;

namespace Vault.Api.Security;

internal sealed class RateLimitingOptions
{
    public const string SectionName = "RateLimiting";

    /// <summary>Per IP, on login/register/refresh. Low, because these are brute-force targets.</summary>
    public int AuthPermitLimit { get; set; } = 10;

    public int AuthWindowSeconds { get; set; } = 60;

    /// <summary>Per user (or per IP when anonymous), on everything else.</summary>
    public int GlobalPermitLimit { get; set; } = 100;

    public int GlobalWindowSeconds { get; set; } = 60;
}

internal static class RateLimiting
{
    public const string AuthPolicy = "auth";

    public static IServiceCollection AddApiRateLimiting(this IServiceCollection services)
    {
        services.AddOptions<RateLimitingOptions>().BindConfiguration(RateLimitingOptions.SectionName);

        services.AddRateLimiter(limiter =>
        {
            limiter.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
            limiter.OnRejected = WriteRejectionAsync;

            limiter.AddPolicy(AuthPolicy, context =>
            {
                var options = Settings(context);
                return RateLimitPartition.GetFixedWindowLimiter($"ip:{ClientIp(context)}", _ =>
                    Window(options.AuthPermitLimit, options.AuthWindowSeconds));
            });

            limiter.GlobalLimiter = PartitionedRateLimiter.Create<HttpContext, string>(context =>
            {
                if (context.Request.Path.StartsWithSegments("/health"))
                {
                    return RateLimitPartition.GetNoLimiter("health"); // probes must never be throttled
                }

                var options = Settings(context);
                var key = context.User.FindFirstValue(JwtRegisteredClaimNames.Sub) is { } userId
                    ? $"user:{userId}"
                    : $"ip:{ClientIp(context)}";

                return RateLimitPartition.GetFixedWindowLimiter(key, _ =>
                    Window(options.GlobalPermitLimit, options.GlobalWindowSeconds));
            });
        });

        return services;
    }

    private static RateLimitingOptions Settings(HttpContext context) =>
        context.RequestServices.GetRequiredService<IOptions<RateLimitingOptions>>().Value;

    // Behind a load balancer this must come from X-Forwarded-For via the ForwardedHeaders
    // middleware (configured in the deployment phase), otherwise every user shares the proxy's IP.
    private static string ClientIp(HttpContext context) =>
        context.Connection.RemoteIpAddress?.ToString() ?? "unknown";

    private static FixedWindowRateLimiterOptions Window(int permits, int seconds) => new()
    {
        PermitLimit = permits,
        Window = TimeSpan.FromSeconds(seconds),
        QueueLimit = 0, // reject immediately; queueing would just hold connections open
    };

    private static async ValueTask WriteRejectionAsync(OnRejectedContext context, CancellationToken cancellationToken)
    {
        var http = context.HttpContext;
        if (context.Lease.TryGetMetadata(MetadataName.RetryAfter, out var retryAfter))
        {
            http.Response.Headers.RetryAfter =
                ((int)Math.Ceiling(retryAfter.TotalSeconds)).ToString(CultureInfo.InvariantCulture);
        }

        var problems = http.RequestServices.GetRequiredService<IProblemDetailsService>();
        await problems.WriteAsync(new ProblemDetailsContext
        {
            HttpContext = http,
            ProblemDetails =
            {
                Status = StatusCodes.Status429TooManyRequests,
                Title = "Too Many Requests",
                Detail = "Rate limit exceeded. Wait for the time in the Retry-After header, then try again.",
                Extensions = { ["code"] = "rate_limited" },
            },
        });
    }
}

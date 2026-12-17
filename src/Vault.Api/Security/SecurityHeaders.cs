namespace Vault.Api.Security;

internal static class SecurityHeaders
{
    /// <summary>
    /// Hardening headers on every response, errors included. Added in OnStarting because the
    /// exception handler clears headers set earlier in the pipeline.
    /// </summary>
    public static IApplicationBuilder UseSecurityHeaders(this IApplicationBuilder app) =>
        app.Use(async (context, next) =>
        {
            context.Response.OnStarting(() =>
            {
                var headers = context.Response.Headers;
                headers.XContentTypeOptions = "nosniff";       // no MIME sniffing
                headers.XFrameOptions = "DENY";                 // no clickjacking via iframes
                headers["Referrer-Policy"] = "no-referrer";
                headers["Cross-Origin-Resource-Policy"] = "same-origin";

                // Responses contain balances and tokens: browsers and proxies must not cache them.
                if (!headers.ContainsKey("Cache-Control"))
                {
                    headers.CacheControl = "no-store";
                }

                // A JSON API never needs to run scripts. The dev-only docs UI does, so it is exempt.
                if (!context.Request.Path.StartsWithSegments("/scalar"))
                {
                    headers.ContentSecurityPolicy = "default-src 'none'; frame-ancestors 'none'";
                }

                return Task.CompletedTask;
            });

            await next(context);
        });
}

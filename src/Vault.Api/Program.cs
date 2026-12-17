using Microsoft.AspNetCore.Diagnostics.HealthChecks;
using Scalar.AspNetCore;
using Vault.Api.Auth;
using Vault.Api.Endpoints;
using Vault.Api.ErrorHandling;
using Vault.Api.Observability;
using Vault.Api.OpenApi;
using Vault.Api.Security;
using Vault.Application;
using Vault.Application.Abstractions;
using Vault.Application.Auth;
using Vault.Infrastructure;
using Vault.Infrastructure.Persistence;

var builder = WebApplication.CreateBuilder(args);

builder.WebHost.ConfigureKestrel(kestrel =>
{
    kestrel.AddServerHeader = false;                     // don't advertise the server software
    kestrel.Limits.MaxRequestBodySize = 64 * 1024;       // a JSON API never needs 30 MB bodies
});

builder.AddObservability();

// Error handling: every failure, expected or not, leaves the API as RFC 9457 Problem Details.
builder.Services.AddProblemDetails(options => options.CustomizeProblemDetails = ProblemDetailsEnricher.Enrich);
builder.Services.AddExceptionHandler<GlobalExceptionHandler>();
builder.Services.AddValidation();

// Security
builder.Services.AddJwtAuthentication();
builder.Services.AddApiRateLimiting();
builder.Services.AddHttpContextAccessor();
builder.Services.AddScoped<IRequestContext, HttpRequestContext>();
builder.Services.AddOptions<AuthOptions>().BindConfiguration(AuthOptions.SectionName);

builder.Services.AddOpenApi(options =>
{
    options.AddDocumentTransformer<BearerSecurityTransformer>();
    options.AddOperationTransformer<BearerSecurityTransformer>();
});
builder.Services.AddApplication();
builder.Services.AddInfrastructure();
builder.Services.AddHealthChecks()
    .AddDbContextCheck<VaultDbContext>("database", tags: ["ready"]);

var app = builder.Build();

app.UseExceptionHandler();
app.UseStatusCodePages();
app.UseSecurityHeaders();

if (app.Environment.IsDevelopment())
{
    app.MapOpenApi().AllowAnonymous();
    app.MapScalarApiReference().AllowAnonymous(); // Interactive API docs at /scalar
    await app.Services.MigrateDatabaseAsync();
}
else
{
    app.UseHsts();
}

app.UseHttpsRedirection();
app.UseAuthentication();
app.UseAuthorization();
app.UseRateLimiter(); // after authentication, so limits can be applied per user

// Liveness: is the process up? Readiness: can it serve traffic (is the database reachable)?
app.MapHealthChecks("/health/live", new HealthCheckOptions { Predicate = _ => false }).AllowAnonymous();
app.MapHealthChecks("/health/ready", new HealthCheckOptions { Predicate = check => check.Tags.Contains("ready") }).AllowAnonymous();

app.MapAuthEndpoints();
app.MapWalletEndpoints();

await app.RunAsync();

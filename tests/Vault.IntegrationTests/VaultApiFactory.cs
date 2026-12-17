using System.Security.Cryptography;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using Testcontainers.PostgreSql;
using Vault.Infrastructure.Persistence;

[assembly: AssemblyFixture(typeof(Vault.IntegrationTests.VaultApiFactory))]

namespace Vault.IntegrationTests;

/// <summary>
/// Boots the real API in memory against a real, throwaway PostgreSQL container.
/// No mocks or in-memory database, so tests catch real SQL, constraint and migration bugs.
/// </summary>
public sealed class VaultApiFactory : WebApplicationFactory<Program>, IAsyncLifetime
{
    private readonly PostgreSqlContainer _postgres = new PostgreSqlBuilder("postgres:18-alpine").Build();

    // A fresh random key per test run, exactly like production: nothing hard-coded.
    private readonly string _signingKey = Convert.ToBase64String(RandomNumberGenerator.GetBytes(64));

    public async ValueTask InitializeAsync()
    {
        await _postgres.StartAsync();
        await Services.MigrateDatabaseAsync();
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Testing");
        builder.ConfigureAppConfiguration((_, config) => config.AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["ConnectionStrings:Vault"] = _postgres.GetConnectionString(),
            ["Jwt:SigningKey"] = _signingKey,

            // Every test client shares one "IP", so limits are lifted here and tested on purpose
            // in RateLimitingTests with a dedicated low-limit instance.
            ["RateLimiting:AuthPermitLimit"] = "10000",
            ["RateLimiting:GlobalPermitLimit"] = "10000",
        }));
    }

    /// <summary>A second API instance over the same database, with configuration overrides.</summary>
    public WebApplicationFactory<Program> WithSettings(IDictionary<string, string?> settings) =>
        WithWebHostBuilder(builder =>
            builder.ConfigureAppConfiguration((_, config) => config.AddInMemoryCollection(settings)));

    public override async ValueTask DisposeAsync()
    {
        await base.DisposeAsync();
        await _postgres.DisposeAsync();
    }
}

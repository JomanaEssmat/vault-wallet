using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Vault.Application.Abstractions;
using Vault.Infrastructure.Persistence;
using Vault.Infrastructure.Security;

namespace Vault.Infrastructure;

public static class DependencyInjection
{
    public static IServiceCollection AddInfrastructure(this IServiceCollection services)
    {
        // The connection string is resolved lazily, so tests (and any other host) can
        // override configuration after Program.cs has registered services.
        services.AddDbContext<VaultDbContext>((provider, options) =>
        {
            var connectionString = provider.GetRequiredService<IConfiguration>().GetConnectionString("Vault")
                ?? throw new InvalidOperationException(
                    "Connection string 'Vault' is missing. Run scripts/setup-dev.ps1 to configure it.");

            options
                .UseNpgsql(connectionString)
                .UseSnakeCaseNamingConvention();
        });

        services.AddScoped<IVaultDbContext>(provider => provider.GetRequiredService<VaultDbContext>());
        services.AddSingleton<IPasswordHasher, IdentityPasswordHasher>();
        return services;
    }
}

using Microsoft.Extensions.DependencyInjection;
using Vault.Application.Audit;
using Vault.Application.Auth;
using Vault.Application.Ledger;
using Vault.Application.Wallets;

namespace Vault.Application;

public static class DependencyInjection
{
    public static IServiceCollection AddApplication(this IServiceCollection services)
    {
        services.AddSingleton(TimeProvider.System);
        services.AddScoped<AuditTrail>();
        services.AddScoped<IdempotentExecutor>();
        services.AddScoped<AuthService>();
        services.AddScoped<WalletService>();
        services.AddScoped<TransferService>();
        return services;
    }
}

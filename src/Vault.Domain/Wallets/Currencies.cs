namespace Vault.Domain.Wallets;

/// <summary>ISO 4217 currencies the platform supports. An allow-list, never a deny-list.</summary>
public static class Currencies
{
    private static readonly HashSet<string> Supported = new(StringComparer.Ordinal)
    {
        "USD", "EUR", "GBP", "EGP", "SAR", "AED",
    };

    public static IReadOnlyCollection<string> All => Supported;

    public static bool IsSupported(string? code) => code is not null && Supported.Contains(code);
}

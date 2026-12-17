using System.ComponentModel.DataAnnotations;

namespace Vault.Api.Contracts;

/// <summary>Shape checks happen here (fast, at the edge). Business rules live in the domain.</summary>
public sealed record OpenWalletRequest
{
    /// <summary>ISO 4217 currency code, for example USD.</summary>
    [Required]
    [StringLength(3, MinimumLength = 3)]
    public string? Currency { get; init; }
}

public sealed record DepositRequest
{
    /// <summary>Amount to deposit, greater than zero with at most 2 decimal places.</summary>
    [Required]
    public decimal? Amount { get; init; }
}

public sealed record TransferRequest
{
    /// <summary>One of your wallets.</summary>
    [Required]
    public Guid? FromWalletId { get; init; }

    /// <summary>The recipient's account email. Money goes to their wallet in the same currency.</summary>
    [Required]
    [StringLength(254)]
    public string? ToEmail { get; init; }

    [Required]
    public decimal? Amount { get; init; }

    [StringLength(140)]
    public string? Note { get; init; }
}

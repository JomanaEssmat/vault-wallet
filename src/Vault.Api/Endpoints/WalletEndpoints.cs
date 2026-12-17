using System.Security.Claims;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;
using Vault.Api.Auth;
using Vault.Api.Contracts;
using Vault.Api.ErrorHandling;
using Vault.Application.Ledger;
using Vault.Application.Wallets;

namespace Vault.Api.Endpoints;

/// <summary>All wallet endpoints require authentication (fallback policy) and act only on the caller's wallets.</summary>
internal static class WalletEndpoints
{
    public static IEndpointRouteBuilder MapWalletEndpoints(this IEndpointRouteBuilder app)
    {
        var wallets = app.MapGroup("/api/v1/wallets").WithTags("Wallets");

        wallets.MapGet("/", ListWallets)
            .WithName(nameof(ListWallets))
            .WithSummary("List my wallets");

        wallets.MapPost("/", OpenWallet)
            .WithName(nameof(OpenWallet))
            .WithSummary("Open a new wallet (one per currency)")
            .ProducesValidationProblem();

        wallets.MapGet("/{id:guid}", GetWallet)
            .WithName(nameof(GetWallet))
            .WithSummary("Get one of my wallets");

        wallets.MapPost("/{id:guid}/deposits", Deposit)
            .WithName(nameof(Deposit))
            .WithSummary("Deposit money into one of my wallets")
            .WithDescription("Requires an Idempotency-Key header. Retrying with the same key never deposits twice.")
            .ProducesValidationProblem();

        wallets.MapGet("/{id:guid}/transactions", History)
            .WithName(nameof(History))
            .WithSummary("The wallet's statement, newest first");

        app.MapPost("/api/v1/transfers", Transfer)
            .WithTags("Transfers")
            .WithName(nameof(Transfer))
            .WithSummary("Send money to another user's wallet in the same currency")
            .WithDescription("Requires an Idempotency-Key header. Retrying with the same key never sends twice.")
            .ProducesValidationProblem();

        return app;
    }

    private static async Task<Ok<IReadOnlyList<WalletResponse>>> ListWallets(
        ClaimsPrincipal user,
        WalletService wallets,
        CancellationToken cancellationToken) =>
        TypedResults.Ok(await wallets.ListAsync(user.GetUserId(), cancellationToken));

    private static async Task<Results<CreatedAtRoute<WalletResponse>, ProblemHttpResult>> OpenWallet(
        OpenWalletRequest request,
        ClaimsPrincipal user,
        WalletService wallets,
        CancellationToken cancellationToken)
    {
        var result = await wallets.OpenAsync(user.GetUserId(), request.Currency, cancellationToken);
        return result.IsSuccess
            ? TypedResults.CreatedAtRoute(result.Value, nameof(GetWallet), new { id = result.Value.Id })
            : result.Error.ToProblem();
    }

    private static async Task<Results<Ok<WalletResponse>, ProblemHttpResult>> GetWallet(
        Guid id,
        ClaimsPrincipal user,
        WalletService wallets,
        CancellationToken cancellationToken)
    {
        var result = await wallets.GetAsync(user.GetUserId(), id, cancellationToken);
        return result.IsSuccess ? TypedResults.Ok(result.Value) : result.Error.ToProblem();
    }

    private static async Task<Results<Ok<WalletResponse>, ProblemHttpResult>> Deposit(
        Guid id,
        DepositRequest request,
        [FromHeader(Name = Idempotency.KeyHeader)] string? idempotencyKey,
        ClaimsPrincipal user,
        HttpContext http,
        WalletService wallets,
        CancellationToken cancellationToken)
    {
        // Amount is guaranteed non-null here: [Required] is validated before the handler runs.
        var result = await wallets.DepositAsync(
            user.GetUserId(), id, request.Amount.GetValueOrDefault(), idempotencyKey, cancellationToken);
        return result.ToHttpResult(http);
    }

    private static async Task<Results<Ok<IReadOnlyList<LedgerEntryResponse>>, ProblemHttpResult>> History(
        Guid id,
        ClaimsPrincipal user,
        WalletService wallets,
        CancellationToken cancellationToken,
        int limit = 50)
    {
        var result = await wallets.HistoryAsync(user.GetUserId(), id, limit, cancellationToken);
        return result.IsSuccess ? TypedResults.Ok(result.Value) : result.Error.ToProblem();
    }

    private static async Task<Results<Ok<TransferResponse>, ProblemHttpResult>> Transfer(
        TransferRequest request,
        [FromHeader(Name = Idempotency.KeyHeader)] string? idempotencyKey,
        ClaimsPrincipal user,
        HttpContext http,
        TransferService transfers,
        CancellationToken cancellationToken)
    {
        var result = await transfers.TransferAsync(
            user.GetUserId(),
            idempotencyKey,
            request.FromWalletId.GetValueOrDefault(),
            request.ToEmail,
            request.Amount.GetValueOrDefault(),
            request.Note,
            cancellationToken);
        return result.ToHttpResult(http);
    }
}

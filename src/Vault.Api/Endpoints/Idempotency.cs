using Microsoft.AspNetCore.Http.HttpResults;
using Vault.Api.ErrorHandling;
using Vault.Application.Ledger;
using Vault.Domain.Common;

namespace Vault.Api.Endpoints;

internal static class Idempotency
{
    /// <summary>IETF draft "The Idempotency-Key HTTP Header Field", as used by Stripe and others.</summary>
    public const string KeyHeader = "Idempotency-Key";

    /// <summary>Tells the client this response is a stored copy: the money moved on an earlier request.</summary>
    public const string ReplayedHeader = "Idempotent-Replayed";

    public static Results<Ok<T>, ProblemHttpResult> ToHttpResult<T>(this Result<Idempotent<T>> result, HttpContext http)
    {
        if (!result.IsSuccess)
        {
            return result.Error.ToProblem();
        }

        if (result.Value.Replayed)
        {
            http.Response.Headers[ReplayedHeader] = "true";
        }

        return TypedResults.Ok(result.Value.Value);
    }
}

namespace Vault.Domain.Common;

/// <summary>
/// The category of an expected failure. The API layer maps each category to an HTTP status code,
/// so the domain never needs to know about HTTP.
/// </summary>
public enum ErrorType
{
    Validation,
    NotFound,
    Conflict,
    BusinessRule,
    Unauthorized,
    Forbidden,
}

/// <summary>
/// An expected, recoverable failure (bad input, missing resource, rule violation).
/// Exceptions are reserved for the unexpected (database down, bugs).
/// </summary>
/// <param name="Code">Stable, machine-readable code clients can switch on, e.g. "wallet.not_found".</param>
/// <param name="Message">Human-readable explanation. Must never contain secrets or internals.</param>
public sealed record Error(string Code, string Message, ErrorType Type)
{
    public static Error Validation(string code, string message) => new(code, message, ErrorType.Validation);

    public static Error NotFound(string code, string message) => new(code, message, ErrorType.NotFound);

    public static Error Conflict(string code, string message) => new(code, message, ErrorType.Conflict);

    public static Error BusinessRule(string code, string message) => new(code, message, ErrorType.BusinessRule);
}

namespace Identity.Application.Validation;

/// <summary>Defines shared validation rules for request identifiers.</summary>
public static class RequestIdentifierValidation
{
    /// <summary>Validates a request correlation identifier.</summary>
    /// <param name="correlationId">The identifier to validate.</param>
    internal static void ValidateCorrelationId(string? correlationId)
    {
        if (!IsValidCorrelationId(correlationId))
        {
            throw new ArgumentException("The correlation ID is invalid.", nameof(correlationId));
        }
    }

    /// <summary>Determines whether a correlation identifier is valid.</summary>
    /// <param name="correlationId">The identifier to validate.</param>
    /// <returns>Whether the identifier is nonempty, at most 64 characters, and contains only allowed ASCII characters.</returns>
    public static bool IsValidCorrelationId(string? correlationId) => IsValid(correlationId, 64);

    /// <summary>Determines whether an idempotency key is valid.</summary>
    /// <param name="idempotencyKey">The key to validate.</param>
    /// <returns>Whether the key is nonempty, at most 128 characters, and contains only allowed ASCII characters.</returns>
    public static bool IsValidIdempotencyKey(string? idempotencyKey) => IsValid(idempotencyKey, 128);

    private static bool IsValid(string? value, int maxLength) =>
        value is { Length: > 0 } && value.Length <= maxLength &&
        value.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_' or '.');
}

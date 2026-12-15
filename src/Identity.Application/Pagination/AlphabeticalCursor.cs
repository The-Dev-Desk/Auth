namespace Identity.Application.Pagination;

/// <summary>Identifies a position in an alphabetically ordered list.</summary>
/// <param name="Value">The name or email used for ordering.</param>
/// <param name="Id">The unique tie-breaker.</param>
public sealed record AlphabeticalCursor(string Value, Guid Id);

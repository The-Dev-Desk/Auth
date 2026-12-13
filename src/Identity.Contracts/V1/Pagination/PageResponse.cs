namespace Identity.Contracts.V1.Pagination;

/// <summary>Contains a page of tenant-scoped results.</summary>
/// <typeparam name="T">The type of item in the page.</typeparam>
/// <param name="Items">The items in the page.</param>
/// <param name="NextCursor">The cursor for the next page, or <see langword="null"/> when there is no next page.</param>
public sealed record PageResponse<T>(IReadOnlyList<T> Items, string? NextCursor);

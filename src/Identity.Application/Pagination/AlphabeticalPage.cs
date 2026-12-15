namespace Identity.Application.Pagination;

/// <summary>Contains an alphabetically ordered page and its continuation position.</summary>
/// <typeparam name="T">The type of item in the page.</typeparam>
/// <param name="Items">The items in the page.</param>
/// <param name="Next">The continuation position, or <see langword="null"/> when no further page exists.</param>
public sealed record AlphabeticalPage<T>(IReadOnlyList<T> Items, AlphabeticalCursor? Next);

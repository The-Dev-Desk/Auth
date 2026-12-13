namespace Identity.Application.Pagination;

/// <summary>Contains a page of tenant-scoped items.</summary>
/// <typeparam name="T">The type of item in the page.</typeparam>
/// <param name="Items">The items in the page.</param>
/// <param name="NextId">The continuation identifier, or <see langword="null"/> when no further page exists.</param>
public sealed record TenantPage<T>(IReadOnlyList<T> Items, Guid? NextId);

using Identity.Application.Pagination;

namespace Identity.Infrastructure.Persistence.Pagination;

/// <summary>Validates tenant pagination and converts over-fetched rows into cursor pages.</summary>
internal static class TenantReadPage
{
    /// <summary>Trims rows to the requested size and emits a cursor when an extra row exists.</summary>
    /// <typeparam name="T">The result row type.</typeparam>
    /// <param name="rows">The ordered rows, including any over-fetched row.</param>
    /// <param name="pageSize">The validated maximum page size.</param>
    /// <param name="id">The selector for a row's cursor identifier.</param>
    /// <returns>The trimmed page and optional continuation cursor.</returns>
    internal static TenantPage<T> Create<T>(IReadOnlyList<T> rows, int pageSize, Func<T, Guid> id) =>
        new([.. rows.Take(pageSize)], rows.Count > pageSize ? id(rows[pageSize - 1]) : null);

    /// <summary>Requires a nonempty tenant identifier and a page size from one through one hundred.</summary>
    /// <param name="organizationId">The tenant identifier.</param>
    /// <param name="pageSize">The requested page size.</param>
    internal static void Validate(Guid organizationId, int pageSize)
    {
        if (organizationId == Guid.Empty)
            throw new ArgumentException("The organization ID must not be empty.", nameof(organizationId));

        if (pageSize is < 1 or > 100)
            throw new ArgumentOutOfRangeException(nameof(pageSize));
    }
}

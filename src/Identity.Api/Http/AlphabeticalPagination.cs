using System.Text.Json;
using Identity.Application.Pagination;
using Microsoft.AspNetCore.WebUtilities;

namespace Identity.Api.Http;

/// <summary>Parses and formats continuation tokens for alphabetical searches.</summary>
internal static class AlphabeticalPagination
{
    /// <summary>Validates the search and page parameters for an alphabetical list.</summary>
    /// <param name="context">The current request.</param>
    /// <param name="kind">The resource-specific sort identifier.</param>
    /// <param name="search">The normalized search text.</param>
    /// <param name="after">The decoded continuation position.</param>
    /// <param name="pageSize">The requested maximum page size.</param>
    /// <returns>Whether the parameters and cursor are valid.</returns>
    internal static bool TryParse(HttpContext context, string kind, out string search, out AlphabeticalCursor? after, out int pageSize)
    {
        search = string.Empty;
        after = null;
        pageSize = 25;
        var sizes = context.Request.Query["pageSize"];
        var searches = context.Request.Query["search"];
        var cursors = context.Request.Query["cursor"];
        if (sizes.Count > 1 || (sizes.Count == 1 && (!int.TryParse(sizes[0], out pageSize) || pageSize is < 1 or > 100)) ||
            searches.Count > 1 || cursors.Count > 1)
            return false;

        search = searches.Count == 1 ? searches[0]?.Trim() ?? string.Empty : string.Empty;
        if (search.Length > 320 || search.Any(char.IsControl))
            return false;
        if (cursors.Count == 0)
            return true;
        if (cursors[0] is not { Length: > 0 and <= 8192 } encoded)
            return false;

        try
        {
            var token = JsonSerializer.Deserialize<Token>(WebEncoders.Base64UrlDecode(encoded));
            if (token is null || token.Kind != kind || token.Search != search ||
                token.Value is null || token.Value.Length > 320 || token.Id == Guid.Empty)
                return false;
            after = new AlphabeticalCursor(token.Value, token.Id);
            return true;
        }
        catch (FormatException)
        {
            return false;
        }
        catch (JsonException)
        {
            return false;
        }
    }

    /// <summary>Encodes a continuation position, binding it to its search and resource.</summary>
    /// <param name="kind">The resource-specific sort identifier.</param>
    /// <param name="search">The normalized search text.</param>
    /// <param name="cursor">The continuation position.</param>
    /// <returns>The opaque token, or <see langword="null"/> for the final page.</returns>
    internal static string? Encode(string kind, string search, AlphabeticalCursor? cursor) =>
        cursor is null ? null : WebEncoders.Base64UrlEncode(JsonSerializer.SerializeToUtf8Bytes(new Token(kind, search, cursor.Value, cursor.Id)));

    private sealed record Token(string Kind, string Search, string Value, Guid Id);
}

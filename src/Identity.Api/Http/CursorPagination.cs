using System.Text;
using Microsoft.AspNetCore.WebUtilities;

namespace Identity.Api.Http;

/// <summary>Parses and formats the API's opaque cursor-pagination tokens.</summary>
internal static class CursorPagination
{
    /// <summary>Validates pagination query parameters and decodes the optional cursor.</summary>
    /// <param name="context">The HTTP context containing the query parameters.</param>
    /// <param name="after">The decoded cursor, or <see langword="null"/> when none is supplied.</param>
    /// <param name="pageSize">The requested page size, defaulting to 25 when omitted.</param>
    /// <returns><see langword="true"/> when the pagination parameters are valid; otherwise, <see langword="false"/>.</returns>
    public static bool TryParse(HttpContext context, out Guid? after, out int pageSize)
    {
        after = null;
        pageSize = 25;

        var sizes = context.Request.Query["pageSize"];
        var cursors = context.Request.Query["cursor"];

        if (sizes.Count > 1 || (sizes.Count == 1 && (!int.TryParse(sizes[0], out pageSize) || pageSize is < 1 or > 100)) || cursors.Count > 1)
            return false;

        if (cursors.Count == 0)
            return true;

        if (cursors[0] is not { Length: 43 } value)
            return false;

        try
        {
            if (!Guid.TryParseExact(Encoding.ASCII.GetString(WebEncoders.Base64UrlDecode(value)), "N", out var parsed))
                return false;

            after = parsed;
            return true;
        }
        catch (FormatException)
        {
            return false;
        }
    }

    /// <summary>Encodes an ID as a pagination cursor.</summary>
    /// <param name="id">The ID to encode, or <see langword="null"/> when there is no next page.</param>
    /// <returns>The encoded cursor, or <see langword="null"/> if no ID was supplied.</returns>
    public static string? Encode(Guid? id) => id.HasValue ? WebEncoders.Base64UrlEncode(Encoding.ASCII.GetBytes(id.Value.ToString("N"))) : null;
}

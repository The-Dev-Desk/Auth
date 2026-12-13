using Identity.Application.Validation;
using Identity.Domain.Organizations;

namespace Identity.Api.Http;

/// <summary>Validates request values using the application's shared validation rules.</summary>
internal static class RequestValidation
{
    /// <summary>Validates an organization name supplied in a request.</summary>
    /// <param name="name">The requested organization name.</param>
    /// <returns><see langword="true"/> if the name is valid; otherwise, <see langword="false"/>.</returns>
    public static bool IsValidOrganizationName(string? name) =>
        OrganizationNameRules.IsValid(name);

    /// <summary>Validates the request's idempotency key header.</summary>
    /// <param name="context">The HTTP context containing the request header.</param>
    /// <param name="key">The single header value, or <see langword="null"/> if exactly one was not supplied.</param>
    /// <returns><see langword="true"/> if the key is valid; otherwise, <see langword="false"/>.</returns>
    public static bool TryIdempotencyKey(HttpContext context, out string? key)
    {
        var values = context.Request.Headers["Idempotency-Key"];
        key = values.Count == 1 ? values[0] : null;

        return RequestIdentifierValidation.IsValidIdempotencyKey(key);
    }
}

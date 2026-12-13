using Identity.Application.Validation;

namespace Identity.Api.Middleware;

/// <summary>Validates correlation IDs and adds request correlation and security response headers.</summary>
/// <param name="next">The next delegate in the request pipeline.</param>
public sealed class RequestContextMiddleware(RequestDelegate next)
{
    /// <summary>The request item key used to store the correlation ID.</summary>
    public const string CorrelationItemKey = "Identity.CorrelationId";

    private const string CorrelationHeader = "X-Correlation-Id";

    /// <summary>Processes the request or returns an error for an invalid correlation ID.</summary>
    /// <param name="context">The current HTTP context.</param>
    /// <returns>A task representing the request processing operation.</returns>
    public async Task InvokeAsync(HttpContext context)
    {
        var supplied = context.Request.Headers[CorrelationHeader];
        var valid = supplied.Count == 0 ||
            (supplied.Count == 1 && IsValidCorrelationId(supplied[0]));
        var correlationId = valid && supplied.Count == 1
            ? supplied[0]!
            : Guid.NewGuid().ToString("N");

        context.Items[CorrelationItemKey] = correlationId;
        context.Response.Headers[CorrelationHeader] = correlationId;
        context.Response.Headers.XContentTypeOptions = "nosniff";
        context.Response.Headers.XFrameOptions = "DENY";

        if (!valid)
        {
            await Results.Problem(
                statusCode: StatusCodes.Status400BadRequest,
                type: "urn:identity:errors:invalid-correlation-id",
                title: "Invalid correlation ID",
                detail: "Supply at most one correlation ID containing 1 to 64 ASCII letters, digits, hyphens, underscores or periods.")
                .ExecuteAsync(context);
            return;
        }

        await next(context);
    }

    /// <summary>Checks whether a correlation ID has the accepted syntax.</summary>
    /// <param name="value">The candidate correlation ID.</param>
    /// <returns><see langword="true"/> when the value is valid; otherwise, <see langword="false"/>.</returns>
    internal static bool IsValidCorrelationId(string? value) => RequestIdentifierValidation.IsValidCorrelationId(value);
}

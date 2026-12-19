using System.Security.Cryptography;
using System.Text;
using Identity.Api.Hosting;
using Identity.Application.Identity;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Data.SqlClient;

namespace Identity.Api.Middleware;

/// <summary>Defines shared rate-limit policies and pseudonymizes identifiers.</summary>
/// <param name="key">The key used to hash identifiers.</param>
/// <param name="anonymousLimit">The anonymous request limit for onboarding.</param>
/// <param name="authenticatedLimit">The authenticated request limit for onboarding.</param>
/// <param name="mutationAnonymousLimit">The anonymous request limit for mutations.</param>
/// <param name="mutationAuthenticatedLimit">The authenticated request limit for mutations.</param>
/// <param name="readAnonymousLimit">The anonymous request limit for reads.</param>
/// <param name="readAuthenticatedLimit">The authenticated request limit for reads.</param>
/// <param name="globalLimit">The global request limit.</param>
internal sealed class SharedRateLimitSettings(
    byte[] key, int anonymousLimit, int authenticatedLimit, int mutationAnonymousLimit,
    int mutationAuthenticatedLimit, int readAnonymousLimit, int readAuthenticatedLimit, int globalLimit)
{
    /// <summary>Hashes a rate-limit identifier using the configured key.</summary>
    /// <param name="value">The identifier to hash.</param>
    /// <returns>The keyed hash.</returns>
    public byte[] Hash(string value) => HMACSHA256.HashData(key, Encoding.UTF8.GetBytes(value));

    /// <summary>Resolves the configured limits for a named policy.</summary>
    /// <param name="name">The rate-limit policy name.</param>
    /// <returns>The policy identifier and its anonymous and authenticated limits.</returns>
    public (byte Policy, int AnonymousLimit, int AuthenticatedLimit) Policy(string? name) => name switch
    {
        IamHosting.OnboardingRateLimit => (1, anonymousLimit, authenticatedLimit),
        IamHosting.TenantMutationRateLimit => (2, mutationAnonymousLimit, mutationAuthenticatedLimit),
        IamHosting.ReadRateLimit => (3, readAnonymousLimit, readAuthenticatedLimit),
        _ => (0, 0, 0)
    };

    /// <summary>Gets the global request limit.</summary>
    public int GlobalLimit => globalLimit;
}

/// <summary>Enforces shared SQL-backed rate limits on API requests.</summary>
/// <param name="next">The next middleware delegate.</param>
/// <param name="settings">The rate-limit policy settings.</param>
/// <param name="logger">The logger.</param>
internal sealed class SharedRateLimitMiddleware(
    RequestDelegate next, SharedRateLimitSettings settings, ILogger<SharedRateLimitMiddleware> logger)
{
    /// <summary>Checks the active policy before passing a request to the next middleware.</summary>
    /// <param name="context">The current request context.</param>
    /// <param name="limiter">The shared rate-limit store.</param>
    /// <returns>A task representing the asynchronous operation.</returns>
    public async Task InvokeAsync(HttpContext context, ISharedRateLimiter limiter)
    {
        if (!context.Request.Path.StartsWithSegments("/v1"))
        {
            await next(context);
            return;
        }

        var subject = context.User.Identity?.IsAuthenticated == true ? context.User.FindFirst("sub")?.Value : null;
        var name = context.GetEndpoint()?.Metadata.GetMetadata<EnableRateLimitingAttribute>()?.PolicyName;
        if (name is not (IamHosting.OnboardingRateLimit or IamHosting.TenantMutationRateLimit or IamHosting.ReadRateLimit))
            name = IamHosting.OnboardingRateLimit;
        var (policy, anonymousLimit, authenticatedLimit) = settings.Policy(name);
        if (policy == 0)
        {
            await next(context);
            return;
        }

        var address = context.Connection.RemoteIpAddress;
        if (address?.IsIPv4MappedToIPv6 == true) address = address.MapToIPv4();
        var sourceHash = settings.Hash("source:" + (address?.ToString() ?? "unknown"));
        var subjectHash = subject is null ? null : settings.Hash("subject:" + subject);
        SharedRateLimitResult result;
        try
        {
            result = await limiter.TryAcquireAsync(policy, settings.Hash("configuration:v1"), sourceHash, subjectHash,
                anonymousLimit, authenticatedLimit, settings.GlobalLimit, context.RequestAborted);
        }
        catch (SqlException error)
        {
            logger.LogWarning("Shared rate-limit store unavailable (SQL error {ErrorNumber}).", error.Number);
            context.Response.Headers.CacheControl = "no-store";
            context.Response.Headers.RetryAfter = "1";
            await Results.Problem(statusCode: StatusCodes.Status503ServiceUnavailable,
                type: "urn:identity:errors:rate-limit-unavailable", title: "Request protection unavailable")
                .ExecuteAsync(context);
            return;
        }

        if (!result.Allowed)
        {
            context.Response.Headers.CacheControl = "no-store";
            context.Response.Headers.RetryAfter = result.RetryAfterSeconds.ToString(
                System.Globalization.CultureInfo.InvariantCulture);
            await Results.Problem(statusCode: StatusCodes.Status429TooManyRequests,
                type: "urn:identity:errors:rate-limited", title: "Too many requests")
                .ExecuteAsync(context);
            return;
        }

        await next(context);
    }
}

using System.Security.Cryptography;
using System.Text;
using Identity.Api.Hosting;
using Identity.Application.Identity;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Data.SqlClient;

namespace Identity.Api.Middleware;

internal sealed class SharedRateLimitSettings(
    byte[] key, int anonymousLimit, int authenticatedLimit, int mutationAnonymousLimit,
    int mutationAuthenticatedLimit, int globalLimit)
{
    public byte[] Hash(string value) => HMACSHA256.HashData(key, Encoding.UTF8.GetBytes(value));

    public (byte Policy, int AnonymousLimit, int AuthenticatedLimit) Policy(string? name) => name switch
    {
        IamHosting.OnboardingRateLimit => (1, anonymousLimit, authenticatedLimit),
        IamHosting.TenantMutationRateLimit => (2, mutationAnonymousLimit, mutationAuthenticatedLimit),
        _ => (0, 0, 0)
    };

    public int GlobalLimit => globalLimit;
}

internal sealed class SharedRateLimitMiddleware(
    RequestDelegate next, SharedRateLimitSettings settings, ILogger<SharedRateLimitMiddleware> logger)
{
    public async Task InvokeAsync(HttpContext context, ISharedRateLimiter limiter)
    {
        if (!context.Request.Path.StartsWithSegments("/v1"))
        {
            await next(context);
            return;
        }

        var subject = context.User.Identity?.IsAuthenticated == true ? context.User.FindFirst("sub")?.Value : null;
        var name = context.GetEndpoint()?.Metadata.GetMetadata<EnableRateLimitingAttribute>()?.PolicyName;
        if (name is not (IamHosting.OnboardingRateLimit or IamHosting.TenantMutationRateLimit))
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

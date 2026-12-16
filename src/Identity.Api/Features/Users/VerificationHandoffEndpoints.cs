using System.Data.Common;
using Identity.Api.Hosting;
using Identity.Api.Http;
using Identity.Application.Features.Invitations.Secrets;
using Identity.Application.Features.Users.Verification;
using Identity.Application.Identity;
using Identity.Contracts.V1.Users;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Identity.Api.Features.Users;

/// <summary>Maps application-managed verification delivery and handoff endpoints.</summary>
internal static class VerificationHandoffEndpoints
{
    /// <summary>Maps the verification endpoints when the feature is enabled.</summary>
    /// <param name="app">The application on which to map endpoints.</param>
    public static void MapVerificationHandoffs(this WebApplication app)
    {
        app.MapPost("/v1/me/verification-handoff", SendAsync)
            .RequireAuthorization(new AuthorizeAttribute { AuthenticationSchemes = JwtBearerDefaults.AuthenticationScheme })
            .RequireRateLimiting(IamHosting.OnboardingRateLimit).WithMetadata(new RequestSizeLimitAttribute(4096))
            .WithSummary("Request an application-managed verification email")
            .WithDescription("Requests delivery for the authenticated identity; acceptance does not guarantee delivery.")
            .Produces(202).ProducesProblem(400).Produces(401).ProducesProblem(404)
            .Produces(413).Produces(415).ProducesProblem(429).ProducesProblem(503);
        app.MapPost("/v1/verification-handoffs/resolve", ResolveAsync)
            .AllowAnonymous().RequireRateLimiting(IamHosting.OnboardingRateLimit)
            .WithMetadata(new RequestSizeLimitAttribute(8192))
            .WithSummary("Resolve an opaque verification handoff")
            .WithDescription("Checks provider state before returning account or invitation details.")
            .Produces<VerificationHandoffResponse>().ProducesProblem(400).ProducesProblem(404)
            .Produces(413).Produces(415).ProducesProblem(429).ProducesProblem(503);
    }

    private static async Task<IResult> SendAsync(HttpContext context, VerificationEmailRequest request,
        VerificationHandoffService service, IVerificationResendLimiter limiter, ILoggerFactory loggerFactory,
        CancellationToken cancellationToken)
    {
        context.Response.Headers.CacheControl = "no-store";
        try
        {
            var issuer = context.User.FindFirst("iss")!.Value;
            var subject = context.User.FindFirst("sub")!.Value;
            var reservation = await limiter.TryAcquireAsync(issuer, subject, cancellationToken);
            if (!reservation.Allowed)
            {
                context.Response.Headers.RetryAfter = reservation.RetryAfterSeconds.ToString(System.Globalization.CultureInfo.InvariantCulture);
                return Results.Problem(statusCode: 429, type: "urn:identity:errors:rate-limited", title: "Too many requests");
            }

            return await service.SendAsync(issuer, subject, request.Invitation, cancellationToken)
                ? Results.Accepted() : ApiProblems.Inaccessible();
        }
        catch (Exception exception) when (exception is IdentityProviderUnavailableException or VerificationDeliveryException or
            InvitationEncryptionKeyUnavailableException or DbException)
        {
            loggerFactory.CreateLogger("VerificationHandoff").LogWarning("Verification email could not be submitted.");
            context.Response.Headers.RetryAfter = "600";
            return Results.Problem(statusCode: 503, type: "urn:identity:errors:verification-unavailable", title: "Verification is temporarily unavailable");
        }
    }

    private static async Task<IResult> ResolveAsync(HttpContext context, ResolveVerificationHandoffRequest request,
        VerificationHandoffService service, ILoggerFactory loggerFactory, CancellationToken cancellationToken)
    {
        context.Response.Headers.CacheControl = "no-store";
        try
        {
            var result = await service.ResolveAsync(request.Credential, cancellationToken);
            return result is null ? ApiProblems.Inaccessible() : Results.Ok(new VerificationHandoffResponse(
                result.Verified, result.Ticket, result.Subject, result.Email, result.Invitation));
        }
        catch (Exception exception) when (exception is IdentityProviderUnavailableException or
            InvitationEncryptionKeyUnavailableException or DbException)
        {
            loggerFactory.CreateLogger("VerificationHandoff").LogWarning("Verification handoff could not be resolved.");
            context.Response.Headers.RetryAfter = "30";
            return Results.Problem(statusCode: 503, type: "urn:identity:errors:verification-unavailable", title: "Verification is temporarily unavailable");
        }
    }
}

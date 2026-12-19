using Identity.Api.Hosting;
using Identity.Api.Http;
using Identity.Api.Middleware;
using Identity.Api.Security;
using Identity.Application.Features.Onboarding;
using Identity.Application.Features.Organizations.Create;
using Identity.Application.Identity;
using Identity.Contracts.V1.Onboarding;
using Identity.Domain.Organizations;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Identity.Api.Features.Onboarding;

/// <summary>Defines the initial organization onboarding endpoint mapping.</summary>
internal static class OnboardingEndpoints
{
    /// <summary>Maps the initial organization onboarding endpoint.</summary>
    /// <param name="app">The application on which to map the endpoint.</param>
    public static void MapOnboarding(this WebApplication app)
    {
        app.MapPost("/v1/onboarding/organizations", CreateAsync)
            .RequireAuthorization(new AuthorizeAttribute { AuthenticationSchemes = JwtBearerDefaults.AuthenticationScheme })
            .RequireRateLimiting(IamHosting.OnboardingRateLimit)
            .AddEndpointFilter(new RequireTenantMfaFilter())
            .WithMetadata(new RequestSizeLimitAttribute(16384))
            .DescribeIdempotencyKey()
            .Produces<CreateOrganizationResponse>(StatusCodes.Status201Created)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .Produces(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .Produces(StatusCodes.Status413PayloadTooLarge)
            .Produces(StatusCodes.Status415UnsupportedMediaType)
            .ProducesProblem(StatusCodes.Status503ServiceUnavailable)
            .ProducesProblem(StatusCodes.Status429TooManyRequests);
    }

    private static async Task<IResult> CreateAsync(HttpContext context, CreateOrganizationRequest request,
        OnboardingService service, CancellationToken cancellationToken)
    {
        context.Response.Headers.CacheControl = "no-store";

        if (!RequestValidation.TryIdempotencyKey(context, out var key))
            return ApiProblems.Create(400, "invalid-idempotency-key", "Invalid idempotency key");

        if (!RequestValidation.IsValidOrganizationName(request.OrganizationName))
        {
            return ApiProblems.Create(400, "invalid-organization-name", "Invalid organization name");
        }
        if (!OrganizationDescriptionRules.IsValid(request.Description))
            return ApiProblems.Create(400, "invalid-organization-description", "Invalid organization description");

        var subject = context.User.FindFirst("sub")!.Value;
        var issuer = context.User.FindFirst("iss")?.Value;

        if (string.IsNullOrWhiteSpace(issuer))
            return ApiProblems.Create(401, "invalid-identity", "Invalid identity");

        var correlationId = (string)context.Items[RequestContextMiddleware.CorrelationItemKey]!;

        try
        {
            var result = await service.CreateOrganizationAsync(issuer, subject, request.OrganizationName, key!, correlationId, cancellationToken, request.Description);
            return Results.Json(result.ToResponse(), statusCode: StatusCodes.Status201Created);
        }
        catch (IdentityNotVerifiedException)
        {
            return ApiProblems.Create(403, "identity-not-verified", "Verified email required");
        }
        catch (InvitationRequiredException)
        {
            return ApiProblems.Create(403, "invitation-required", "An invitation is required");
        }
        catch (IdentityAlreadyRegisteredException)
        {
            return ApiProblems.Create(409, "identity-already-registered", "Identity already registered");
        }
        catch (EmailAlreadyRegisteredException)
        {
            return ApiProblems.Create(409, "email-already-registered", "Email already registered");
        }
        catch (IdempotencyConflictException)
        {
            return ApiProblems.Create(409, "idempotency-conflict", "Idempotency key conflict");
        }
        catch (OrganizationCreationAttemptException)
        {
            return ApiProblems.Create(409, "organization-attempt-closed", "Organization creation attempt unavailable");
        }
        catch (IdentityProviderUnavailableException)
        {
            context.Response.Headers.RetryAfter = "30";
            return ApiProblems.Create(503, "identity-provider-unavailable", "Identity provider unavailable");
        }
    }
}

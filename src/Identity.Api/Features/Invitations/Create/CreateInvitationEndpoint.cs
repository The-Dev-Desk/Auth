using System.Globalization;
using Identity.Api.Http;
using Identity.Application.Features.Catalog;
using Identity.Application.Features.Invitations;
using Identity.Application.Features.Invitations.Create;
using Identity.Contracts.V1.Invitations;
using Identity.Domain;

namespace Identity.Api.Features.Invitations.Create;

/// <summary>Handles creation of tenant invitations.</summary>
internal static class CreateInvitationEndpoint
{
    /// <summary>Creates an invitation and translates its outcome into an HTTP response.</summary>
    /// <param name="context">The current HTTP request context.</param>
    /// <param name="request">The requested invitation details.</param>
    /// <param name="catalog">The catalog reader used to validate the requested role.</param>
    /// <param name="service">The application service that creates the invitation.</param>
    /// <param name="cancellationToken">The token used to cancel the operation.</param>
    /// <returns>The HTTP result for the creation outcome.</returns>
    internal static async Task<IResult> CreateAsync(HttpContext context, CreateInvitationRequest request, ICatalogReader catalog,
        CreateInvitationService service, CancellationToken cancellationToken)
    {
        context.Response.Headers.CacheControl = "no-store";

        if (!RequestValidation.TryIdempotencyKey(context, out var key))
            return ApiProblems.Create(400, "invalid-idempotency-key", "Invalid idempotency key");

        var role = (await catalog.GetRolesAsync(cancellationToken)).SingleOrDefault(x => x.Id == request.RoleId);

        if (role is null || role.Code == RoleCodes.Owner)
            return ApiProblems.Create(400, "invalid-invitation", "Invalid invitation request");

        Task<InvitationCreationResult> operation;

        try
        {
            operation = service.CreateAsync(new CreateInvitationInput(TenantHttp.Issuer(context), TenantHttp.Subject(context),
                TenantHttp.Tenant(context), request.Email, role.Code, request.ExpiresAt, key!, TenantHttp.Correlation(context)), cancellationToken);
        }
        catch (ArgumentException)
        {
            return ApiProblems.Create(400, "invalid-invitation", "Invalid invitation request");
        }

        var result = await operation;
        return result.Status switch
        {
            InvitationCreationStatus.Created or InvitationCreationStatus.Replayed => Created(context, result.Invitation!, result.Status == InvitationCreationStatus.Replayed),
            InvitationCreationStatus.Inaccessible => ApiProblems.Inaccessible(),
            InvitationCreationStatus.Forbidden => ApiProblems.Create(403, "forbidden", "Insufficient permission"),
            InvitationCreationStatus.AlreadyPending => ApiProblems.Create(409, "invitation-already-pending", "Invitation already pending"),
            InvitationCreationStatus.AlreadyMember => ApiProblems.Create(409, "invitation-already-member", "Recipient is already a member"),
            InvitationCreationStatus.IdempotencyConflict => ApiProblems.Create(409, "idempotency-conflict", "Idempotency key conflict"),
            InvitationCreationStatus.InvalidExpiration => ApiProblems.Create(400, "invalid-invitation", "Invalid invitation request"),
            _ => throw new InvalidOperationException("Unknown invitation creation result.")
        };
    }

    private static IResult Created(HttpContext context, InvitationMetadata invitation, bool replay)
    {
        context.Response.Headers.ETag = $"\"{invitation.Version.ToString(CultureInfo.InvariantCulture)}\"";
        return Results.Json(invitation.ToResponse(), statusCode: replay ? StatusCodes.Status200OK : StatusCodes.Status201Created);
    }
}

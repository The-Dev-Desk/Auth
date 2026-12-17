using Identity.Api.Features.Invitations.Accept;
using Identity.Api.Features.Invitations.Create;
using Identity.Api.Features.Invitations.Prepare;
using Identity.Api.Features.Invitations.Resend;
using Identity.Api.Features.Invitations.Revoke;
using Identity.Api.Hosting;
using Identity.Api.Security;
using Identity.Contracts.V1.Invitations;
using Identity.Contracts.V1.Pagination;
using Identity.Domain;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Identity.Api.Features.Invitations;

/// <summary>Defines the invitation endpoint mappings.</summary>
internal static class InvitationEndpoints
{
    /// <summary>Maps invitation listing, creation, revocation, and acceptance endpoints.</summary>
    /// <param name="app">The application on which to map the endpoints.</param>
    public static void MapInvitations(this WebApplication app)
    {
        app.MapPost("/v1/invitations/prepare", PrepareInvitationEndpoint.PrepareAsync)
            .AllowAnonymous().RequireRateLimiting(IamHosting.OnboardingRateLimit)
            .WithMetadata(new RequestSizeLimitAttribute(4096))
            .WithSummary("Prepare an invitation for authentication")
            .WithDescription("Validates the invitation credential and provides connection-scoped account guidance without accepting it.")
            .Produces<PrepareInvitationResponse>().ProducesProblem(400).ProducesProblem(404)
            .Produces(413).Produces(415).ProducesProblem(429);
        app.MapGet("/v1/invitations", ListInvitationsEndpoint.ListAsync)
            .RequireAuthorization(new AuthorizeAttribute { AuthenticationSchemes = JwtBearerDefaults.AuthenticationScheme })
            .RequireRateLimiting(IamHosting.OnboardingRateLimit)
            .AddEndpointFilter(new TenantAuthorizationFilter(PermissionCodes.Tenant.InvitationRead))
            .DescribeTenantHeader().DescribePagination().DescribeInvitationView().Produces<PageResponse<InvitationResponse>>()
            .ProducesProblem(400).Produces(401).ProducesProblem(403).ProducesProblem(404).ProducesProblem(429);
        var administration = app.MapGroup("/v1/invitations")
            .RequireAuthorization(new AuthorizeAttribute { AuthenticationSchemes = JwtBearerDefaults.AuthenticationScheme })
            .RequireRateLimiting(IamHosting.OnboardingRateLimit);
        administration.MapPost("", CreateInvitationEndpoint.CreateAsync).WithMetadata(new RequestSizeLimitAttribute(4096))
            .AddEndpointFilter(new TenantAuthorizationFilter(PermissionCodes.Tenant.InvitationWrite))
            .DescribeTenantHeader().DescribeIdempotencyKey()
            .Produces<InvitationResponse>().Produces<InvitationResponse>(StatusCodes.Status201Created)
            .DescribeVersionResponse("200", "201")
            .ProducesProblem(400).Produces(401).ProducesProblem(403).ProducesProblem(404).ProducesProblem(409)
            .Produces(413).Produces(415).ProducesProblem(429).ProducesProblem(503);
        administration.MapPost("/{invitationId:guid}/revoke", RevokeInvitationEndpoint.RevokeAsync)
            .AddEndpointFilter(new TenantAuthorizationFilter(PermissionCodes.Tenant.InvitationWrite))
            .DescribeTenantHeader().DescribeExpectedVersion().Produces<RevokeInvitationResponse>().DescribeVersionResponse("200")
            .ProducesProblem(400).Produces(401).ProducesProblem(403).ProducesProblem(404).ProducesProblem(409)
            .ProducesProblem(412).ProducesProblem(428).ProducesProblem(429);
        administration.MapPost("/{invitationId:guid}/resend", ResendInvitationEndpoint.ResendAsync)
            .WithSummary("Queue a replacement invitation link")
            .WithDescription("Invalidates the previous link and queues a replacement; delivery is not guaranteed.")
            .AddEndpointFilter(new TenantAuthorizationFilter(PermissionCodes.Tenant.InvitationWrite))
            .DescribeTenantHeader().DescribeExpectedVersion().DescribeIdempotencyKey().Produces<InvitationResponse>().DescribeVersionResponse("200")
            .ProducesProblem(400).Produces(401).ProducesProblem(403).ProducesProblem(404).ProducesProblem(409)
            .ProducesProblem(412).ProducesProblem(428).ProducesProblem(429).ProducesProblem(503);
        administration.MapPost("/accept", AcceptInvitationEndpoint.AcceptAsync).WithMetadata(new RequestSizeLimitAttribute(4096))
            .Produces<AcceptInvitationResponse>()
            .ProducesProblem(400).Produces(401).ProducesProblem(403).ProducesProblem(404).ProducesProblem(409)
            .Produces(413).Produces(415).ProducesProblem(429).ProducesProblem(503);
    }
}

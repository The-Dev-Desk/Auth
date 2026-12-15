using Identity.Api.Http;
using Identity.Application.Features.Invitations.Resend;

namespace Identity.Api.Features.Invitations.Resend;

/// <summary>Handles replacement invitation delivery requests.</summary>
internal static class ResendInvitationEndpoint
{
    /// <summary>Queues a replacement invitation link or returns its replay.</summary>
    /// <param name="context">The current HTTP request.</param>
    /// <param name="invitationId">The invitation to resend.</param>
    /// <param name="service">The resend application service.</param>
    /// <param name="cancellationToken">A token for cancelling the operation.</param>
    /// <returns>The resend outcome.</returns>
    internal static async Task<IResult> ResendAsync(HttpContext context, Guid invitationId, ResendInvitationService service,
        CancellationToken cancellationToken)
    {
        context.Response.Headers.CacheControl = "no-store";
        if (invitationId == Guid.Empty)
            return ApiProblems.Inaccessible();
        if (!TenantHttp.TryVersion(context, out var version, out var error))
            return error!;
        if (!RequestValidation.TryIdempotencyKey(context, out var key))
            return ApiProblems.Create(400, "invalid-idempotency-key", "Invalid idempotency key");

        var result = await service.ResendAsync(new InvitationResendInput(TenantHttp.Issuer(context), TenantHttp.Subject(context),
            TenantHttp.Tenant(context), invitationId, version, key!, TenantHttp.Correlation(context)), cancellationToken);
        return result.Status switch
        {
            InvitationResendStatus.Queued or InvitationResendStatus.Replayed => TenantHttp.Versioned(context,
                result.Invitation!.Version, result.Invitation.ToResponse()),
            InvitationResendStatus.Inaccessible => ApiProblems.Inaccessible(),
            InvitationResendStatus.Forbidden => ApiProblems.Create(403, "forbidden", "Insufficient permission"),
            InvitationResendStatus.PreconditionFailed => TenantHttp.PreconditionFailed(),
            InvitationResendStatus.NotPending => ApiProblems.Create(409, "invitation-not-pending", "Invitation cannot be resent"),
            InvitationResendStatus.AlreadyMember => ApiProblems.Create(409, "invitation-already-member", "Recipient is already a member"),
            InvitationResendStatus.IdempotencyConflict => ApiProblems.Create(409, "idempotency-conflict", "Idempotency key conflict"),
            InvitationResendStatus.RateLimited => RateLimited(context),
            _ => throw new InvalidOperationException("Unknown invitation resend result.")
        };
    }

    private static IResult RateLimited(HttpContext context)
    {
        context.Response.Headers.RetryAfter = "60";
        return ApiProblems.Create(429, "invitation-resend-rate-limited", "Invitation was resent recently");
    }
}

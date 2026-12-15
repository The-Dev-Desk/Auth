using Identity.Application.Features.Invitations.Accept;
using Identity.Application.Identity;
using Identity.Infrastructure.Persistence.Auditing;
using Identity.Infrastructure.Persistence.Concurrency;
using Identity.Infrastructure.Persistence.Database;
using Identity.Infrastructure.Persistence.Entities;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace Identity.Infrastructure.Persistence.Invitations.Accept;

/// <summary>Locks invitation acceptance state and atomically creates identity links, memberships, and audit records.</summary>
/// <param name="db">The authentication database context.</param>
/// <param name="transaction">The database transaction owned by this adapter.</param>
/// <param name="timeProvider">The clock used to timestamp audit records.</param>
/// <param name="profile">The accepting user's trusted provider profile.</param>
/// <param name="invitationId">The invitation identified by the supplied credential.</param>
/// <param name="correlationId">The request correlation identifier.</param>
internal sealed class InvitationAcceptanceTransaction(IdentityDbContext db, IDbContextTransaction transaction, TimeProvider timeProvider,
    IdentityProfile profile, Guid invitationId, string correlationId) : IInvitationAcceptanceTransaction
{
    private Invitation? invitation;
    private bool disposed;

    /// <inheritdoc />
    public async Task<InvitationAcceptanceState?> ReadInvitationAsync(CancellationToken cancellationToken)
    {
        await CoreLock.AcquireAsync(db, cancellationToken);
        var organizationId = await db.Set<Invitation>().AsNoTracking().Where(x => x.Id == invitationId)
            .Select(x => (Guid?)x.OrganizationId).SingleOrDefaultAsync(cancellationToken);

        if (organizationId is null)
            return null;

        await db.Database.ExecuteSqlInterpolatedAsync($"""
            SELECT Id FROM dbo.Organizations WITH (UPDLOCK, HOLDLOCK) WHERE Id = {organizationId.Value};
            SELECT Id FROM dbo.Invitations WITH (UPDLOCK, HOLDLOCK) WHERE Id = {invitationId};
            """, cancellationToken);

        invitation = await db.Set<Invitation>().SingleOrDefaultAsync(x => x.Id == invitationId && x.OrganizationId == organizationId.Value, cancellationToken);

        if (invitation is null)
            return null;

        var active = await db.Set<Organization>().AsNoTracking().AnyAsync(x => x.Id == organizationId.Value && x.Status == "active", cancellationToken);
        return new InvitationAcceptanceState(invitation.Id, invitation.OrganizationId, invitation.TokenHash, invitation.NormalizedEmail,
            invitation.Status, invitation.RoleCode, invitation.ExpiresAt, invitation.AcceptedByUserId, invitation.Version, active);
    }

    /// <inheritdoc />
    public async Task<InvitationAcceptanceIdentity> ReadIdentityAsync(Guid organizationId, CancellationToken cancellationToken)
    {
        var userId = await db.Set<ExternalIdentity>().AsNoTracking().Where(x => x.Issuer == profile.Issuer && x.Subject == profile.Subject)
            .Select(x => (Guid?)x.UserId).SingleOrDefaultAsync(cancellationToken);

        if (!userId.HasValue)
            return new(null, true);

        await db.Database.ExecuteSqlInterpolatedAsync($"""
            SELECT Id FROM dbo.ExternalIdentities WITH (UPDLOCK, HOLDLOCK) WHERE UserId = {userId.Value};
            SELECT Id FROM dbo.Users WITH (UPDLOCK, HOLDLOCK) WHERE Id = {userId.Value};
            SELECT Id FROM dbo.Memberships WITH (UPDLOCK, HOLDLOCK) WHERE OrganizationId = {organizationId} AND UserId = {userId.Value};
            """, cancellationToken);

        var valid = await db.Set<ExternalIdentity>().AnyAsync(x => x.Issuer == profile.Issuer && x.Subject == profile.Subject && x.UserId == userId.Value, cancellationToken) &&
            await db.Set<User>().AsNoTracking().AnyAsync(x => x.Id == userId.Value && x.Status == "active", cancellationToken);
        return new(userId, valid);
    }

    /// <inheritdoc />
    public Task<bool> HasMembershipAsync(Guid organizationId, Guid userId, bool activeOnly, CancellationToken cancellationToken) =>
        db.Set<Membership>().AsNoTracking().AnyAsync(x => x.OrganizationId == organizationId && x.UserId == userId && (!activeOnly || x.IsActive), cancellationToken);

    /// <inheritdoc />
    public async Task<InvitationAcceptanceResult> CompleteAsync(InvitationAcceptanceState state, Guid? existingUserId, CancellationToken cancellationToken)
    {
        if (invitation is null || invitation.Id != state.Id || invitation.OrganizationId != state.OrganizationId || invitation.Version != state.Version)
            throw new InvalidOperationException("The invitation does not match the locked acceptance state.");

        var createdUser = !existingUserId.HasValue;
        var userId = existingUserId ?? Guid.NewGuid();
        var membershipId = Guid.NewGuid();
        var attemptedNewIdentity = false;
        var now = timeProvider.GetUtcNow();

        try
        {
            if (createdUser)
            {
                var normalizedEmail = profile.Email.ToUpperInvariant();
                if (await db.Set<User>().AnyAsync(x => x.NormalizedEmail == normalizedEmail, cancellationToken))
                    return new(InvitationAcceptanceStatus.EmailAlreadyRegistered);

                await db.Database.ExecuteSqlInterpolatedAsync($"""
                    EXEC dbo.usp_CreateUserAndMembership @UserId={userId},
                        @Email={profile.Email}, @NormalizedEmail={normalizedEmail}, @OrganizationId={state.OrganizationId},
                        @MembershipId={membershipId}, @RoleCode={invitation.RoleCode};
                    """, cancellationToken);
                attemptedNewIdentity = true;
                db.Add(new ExternalIdentity { Id = Guid.NewGuid(), UserId = userId, Issuer = profile.Issuer, Subject = profile.Subject });
                AddEvent("user.created", "user", userId);
            }
            else
            {
                await db.Database.ExecuteSqlInterpolatedAsync($"""
                    EXEC dbo.usp_AddMembership @UserId={userId}, @OrganizationId={state.OrganizationId},
                        @MembershipId={membershipId}, @RoleCode={invitation.RoleCode};
                    """, cancellationToken);
            }

            invitation.Status = "accepted";
            invitation.AcceptedByUserId = userId;
            invitation.Version = checked(invitation.Version + 1);
            AddEvent("membership.created", "membership", membershipId);
            AddEvent("invitation.accepted", "invitation", invitationId);
            await db.Set<OutboxSecret>().Where(x => x.OrganizationId == state.OrganizationId && x.InvitationId == invitationId).ExecuteDeleteAsync(cancellationToken);
            await db.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            return new(InvitationAcceptanceStatus.Accepted, state.OrganizationId, userId);
        }
        catch (DbUpdateException exception) when (attemptedNewIdentity && exception.InnerException is SqlException { Number: 2601 or 2627 })
        {
            await DisposeAsync();

            if (await db.Set<ExternalIdentity>().AsNoTracking().AnyAsync(
                x => x.Issuer == profile.Issuer && x.Subject == profile.Subject, cancellationToken))
                return new(InvitationAcceptanceStatus.IdentityConflict);

            throw;
        }

        void AddEvent(string action, string targetType, Guid targetId) =>
            db.Add(AuditRecords.ForUser(state.OrganizationId, userId, action, targetType, targetId, now, correlationId));
    }

    /// <inheritdoc />
    public async ValueTask DisposeAsync()
    {
        if (disposed)
            return;

        disposed = true;
        await transaction.DisposeAsync();
    }
}

using Identity.Application.Features.Invitations.Prepare;
using Identity.Infrastructure.Persistence.Database;
using Identity.Infrastructure.Persistence.Entities;
using Microsoft.EntityFrameworkCore;

namespace Identity.Infrastructure.Persistence.Invitations.Prepare;

/// <summary>Reads active invitation credentials for pre-authentication preparation.</summary>
/// <param name="db">The identity database.</param>
/// <param name="timeProvider">The expiration clock.</param>
internal sealed class InvitationPreparationStore(IdentityDbContext db, TimeProvider timeProvider) : IInvitationPreparationStore
{
    /// <inheritdoc />
    public Task<InvitationPreparationData?> FindAsync(Guid invitationId, CancellationToken cancellationToken)
    {
        var now = timeProvider.GetUtcNow();
        return (from invitation in db.Set<Invitation>().AsNoTracking()
                join organization in db.Set<Organization>().AsNoTracking() on invitation.OrganizationId equals organization.Id
                where invitation.Id == invitationId &&
                    ((invitation.Status == "pending" && invitation.ExpiresAt > now) || invitation.Status == "accepted") &&
                    organization.Status == "active"
                select new InvitationPreparationData(invitation.Email, invitation.TokenHash, invitation.Status == "accepted", invitation.OrganizationId, organization.Name))
            .SingleOrDefaultAsync(cancellationToken);
    }
}

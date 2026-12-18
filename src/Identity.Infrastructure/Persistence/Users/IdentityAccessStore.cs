using Identity.Application.Identity;
using Identity.Infrastructure.Persistence.Database;
using Identity.Infrastructure.Persistence.Entities;
using Microsoft.EntityFrameworkCore;

namespace Identity.Infrastructure.Persistence.Users;

/// <summary>Checks current local account status for a validated provider identity.</summary>
/// <param name="db">The identity database context.</param>
internal sealed class IdentityAccessStore(IdentityDbContext db) : IIdentityAccessStore
{
    /// <inheritdoc />
    public Task<bool> IsBlockedAsync(string issuer, string subject, CancellationToken cancellationToken) =>
        IsBlockedAsync(db, issuer, subject, cancellationToken);

    /// <summary>Checks whether a registered provider identity belongs to a non-active local user.</summary>
    /// <param name="db">The identity database context.</param>
    /// <param name="issuer">The identity provider issuer.</param>
    /// <param name="subject">The provider subject.</param>
    /// <param name="cancellationToken">A token for cancelling the operation.</param>
    /// <returns>Whether the local user is blocked.</returns>
    internal static Task<bool> IsBlockedAsync(IdentityDbContext db, string issuer, string subject, CancellationToken cancellationToken) =>
        (from identity in db.Set<ExternalIdentity>().AsNoTracking()
         join user in db.Set<User>().AsNoTracking() on identity.UserId equals user.Id
         where identity.Issuer == issuer && identity.Subject == subject && user.Status != "active"
         select user.Id).AnyAsync(cancellationToken);
}

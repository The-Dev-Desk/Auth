using Auth.Application.Authorization;
using Auth.Application.Features.Organizations.Update;
using Auth.Infrastructure.Persistence.Auditing;
using Auth.Infrastructure.Persistence.Authorization;
using Auth.Infrastructure.Persistence.Database;
using Auth.Infrastructure.Persistence.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace Auth.Infrastructure.Persistence.Organizations.Update;

/// <summary>Adapts an organization update transaction to SQL Server.</summary>
/// <param name="db">The authentication database context.</param>
/// <param name="transaction">The database transaction owned by this adapter.</param>
/// <param name="timeProvider">The clock used to timestamp audit records.</param>
internal sealed class OrganizationUpdateTransaction(AuthDbContext db, IDbContextTransaction transaction, TimeProvider timeProvider)
    : IOrganizationUpdateTransaction
{
    /// <inheritdoc />
    public async Task<TenantActor?> FindActorAsync(string issuer, string subject, Guid organizationId, CancellationToken cancellationToken)
    {
        var actor = await LockedTenantActor.FindAsync(db, issuer, subject, organizationId, cancellationToken);
        return actor is null ? null : new TenantActor(actor.UserId, actor.Permissions);
    }

    /// <inheritdoc />
    public async Task<OrganizationUpdateState> ReadAsync(Guid organizationId, CancellationToken cancellationToken)
    {
        var organization = await db.Set<Organization>().AsNoTracking().SingleAsync(x => x.Id == organizationId, cancellationToken);
        return new OrganizationUpdateState(organization.Id, organization.Name, organization.Status, organization.Version);
    }

    /// <inheritdoc />
    public async Task CompleteAsync(OrganizationUpdateState state, Guid actorUserId, string? name, bool archive,
        long expectedVersion, string correlationId, CancellationToken cancellationToken)
    {
        await db.Database.ExecuteSqlInterpolatedAsync($"""
            EXEC dbo.usp_UpdateOrganization @OrganizationId={state.Id}, @ExpectedVersion={expectedVersion},
                @Name={name}, @Archive={archive};
            """, cancellationToken);
        db.Add(AuditRecords.ForUser(state.Id, actorUserId, archive ? "organization.archived" : "organization.updated",
            "organization", state.Id, timeProvider.GetUtcNow(), correlationId,
            beforeJson: AuditRecords.Serialize(new { state.Name, state.Status }),
            afterJson: AuditRecords.Serialize(new { Name = archive ? state.Name : name, Status = archive ? "archived" : state.Status })));
        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
    }

    /// <inheritdoc />
    public ValueTask DisposeAsync() => transaction.DisposeAsync();
}

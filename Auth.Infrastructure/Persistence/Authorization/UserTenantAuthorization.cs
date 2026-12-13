using Auth.Application.Authorization;
using Auth.Domain;
using Auth.Infrastructure.Persistence.Database;
using Auth.Infrastructure.Persistence.Entities;
using Microsoft.EntityFrameworkCore;

namespace Auth.Infrastructure.Persistence.Authorization;

/// <summary>Evaluates active tenant membership, persisted permissions, and strong-authentication requirements.</summary>
internal sealed class UserTenantAuthorization : IUserTenantAuthorization
{
    private readonly AuthDbContext db;

    /// <summary>Initializes database-backed tenant authorization.</summary>
    /// <param name="db">The authentication database context.</param>
    public UserTenantAuthorization(AuthDbContext db) => this.db = db;

    /// <inheritdoc />
    public async Task<TenantAccessDecision> CheckAccessAsync(
        string issuer,
        string subject,
        Guid organizationId,
        string? permission,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(issuer);
        ArgumentException.ThrowIfNullOrWhiteSpace(subject);

        if (organizationId == Guid.Empty)
        {
            throw new ArgumentException("The organization ID must not be empty.", nameof(organizationId));
        }

        if (permission is not null && !TenantPermissionCatalog.Contains(permission))
        {
            throw new ArgumentException("The permission is not a recognized tenant permission.", nameof(permission));
        }

        var result = await (from identity in db.Set<ExternalIdentity>().AsNoTracking()
                            join user in db.Set<User>().AsNoTracking() on identity.UserId equals user.Id
                            join membership in db.Set<Membership>().AsNoTracking() on user.Id equals membership.UserId
                            join organization in db.Set<Organization>().AsNoTracking() on membership.OrganizationId equals organization.Id
                            join role in db.Set<Role>().AsNoTracking() on membership.RoleCode equals role.Code
                            where identity.Issuer == issuer && identity.Subject == subject && organization.Id == organizationId
                                  && user.Status == "active" && organization.Status == "active" && membership.IsActive
                            select new
                            {
                                membership.RoleCode,
                                HasPermission = permission == null || (from grant in db.Set<RolePermission>()
                                                                       join entry in db.Set<Permission>() on grant.PermissionId equals entry.Id
                                                                       where grant.RoleId == role.Id && entry.Code == permission
                                                                       select grant).Any()
                            }).SingleOrDefaultAsync(cancellationToken);

        if (result is null)
        {
            return new(TenantAuthorizationDecision.Inaccessible, false);
        }

        if (!result.HasPermission)
        {
            return new(TenantAuthorizationDecision.Forbidden, false);
        }

        var requiresMfa = result.RoleCode is RoleCodes.Owner or RoleCodes.Admin || permission is
            PermissionCodes.Tenant.OrganizationWrite or PermissionCodes.Tenant.UserWrite or PermissionCodes.Tenant.UserDelete or
            PermissionCodes.Tenant.MembershipWrite or PermissionCodes.Tenant.InvitationRead or PermissionCodes.Tenant.InvitationWrite or
            PermissionCodes.Tenant.AuditRead;

        return new(TenantAuthorizationDecision.Granted, requiresMfa);
    }
}

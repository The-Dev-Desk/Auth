using Identity.Application.Authorization;
using Identity.Application.Features.Memberships;
using Identity.Application.Features.Memberships.Remove;
using Identity.Domain;
using Identity.Domain.Memberships;

namespace Identity.UnitTests.Features.Memberships;

/// <summary>Records membership mutation transaction calls.</summary>
internal sealed class MembershipMutationFake : IMembershipMutationStore, IMembershipMutationTransaction
{
    /// <summary>Gets the test organization identifier.</summary>
    public Guid OrganizationId { get; } = Guid.NewGuid();
    /// <summary>Gets the test actor identifier.</summary>
    public Guid ActorId { get; } = Guid.NewGuid();
    /// <summary>Gets the test membership identifier.</summary>
    public Guid MemberId { get; } = Guid.NewGuid();
    /// <summary>Gets the test member's user identifier.</summary>
    public Guid UserId { get; } = Guid.NewGuid();
    /// <summary>Gets the recorded operation names in order.</summary>
    public List<string> Calls { get; } = [];
    /// <summary>Gets the last actor lookup arguments.</summary>
    public (string Issuer, string Subject, Guid OrganizationId)? ActorRequest { get; private set; }
    /// <summary>Gets or sets the actor returned by lookup.</summary>
    public TenantActor? Actor { get; set; }
    /// <summary>Gets or sets the membership state returned by lookup.</summary>
    public MembershipState? State { get; set; }
    /// <summary>Gets or sets the removal context returned by lookup.</summary>
    public MembershipRemovalContext Context { get; set; }
    /// <summary>Gets or sets the permissions returned for a role.</summary>
    public IReadOnlyList<string> RolePermissions { get; set; } = [];
    /// <summary>Gets the last membership removal arguments.</summary>
    public (Membership Membership, Guid Actor, long Version, string CorrelationId, CancellationToken Token)? Removal { get; private set; }
    /// <summary>Gets the last role change arguments.</summary>
    public (Membership Membership, Guid Actor, string Role, long Version, string CorrelationId, CancellationToken Token)? RoleChange { get; private set; }
    /// <summary>Gets or sets the exception thrown during mutation.</summary>
    public Exception? MutationError { get; set; }

    /// <summary>Creates a fake with a permitted actor and active membership.</summary>
    public MembershipMutationFake()
    {
        Actor = new TenantActor(ActorId, [PermissionCodes.Tenant.UserDelete, PermissionCodes.Tenant.MembershipWrite]);
        State = new MembershipState(new Membership(MemberId, OrganizationId, UserId, RoleCodes.User, true), 3);
        Context = new MembershipRemovalContext(ActorId, 2);
    }

    /// <inheritdoc />
    public Task<IMembershipMutationTransaction> BeginAsync(CancellationToken cancellationToken)
    {
        Calls.Add("begin");
        return Task.FromResult<IMembershipMutationTransaction>(this);
    }

    /// <inheritdoc />
    public Task<TenantActor?> FindActorAsync(string issuer, string subject, Guid organizationId, CancellationToken cancellationToken)
    {
        Calls.Add("actor");
        ActorRequest = (issuer, subject, organizationId);
        return Task.FromResult(Actor);
    }

    /// <inheritdoc />
    public Task<MembershipState?> ReadMembershipAsync(Guid organizationId, Guid membershipId, CancellationToken cancellationToken)
    {
        Calls.Add("membership");
        return Task.FromResult(State);
    }

    /// <inheritdoc />
    public Task<MembershipRemovalContext> ReadRemovalContextAsync(Guid organizationId, Guid userId, CancellationToken cancellationToken)
    {
        Calls.Add("removal-context");
        return Task.FromResult(Context);
    }

    /// <inheritdoc />
    public Task<IReadOnlyList<string>> ReadRolePermissionsAsync(string roleCode, CancellationToken cancellationToken)
    {
        Calls.Add("role-permissions");
        return Task.FromResult(RolePermissions);
    }

    /// <inheritdoc />
    public Task RemoveAsync(Membership membership, Guid actorUserId, long expectedVersion, string correlationId, CancellationToken cancellationToken)
    {
        Calls.Add("remove");
        Removal = (membership, actorUserId, expectedVersion, correlationId, cancellationToken);
        if (MutationError is not null) throw MutationError;
        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public Task ChangeRoleAsync(Membership membership, Guid actorUserId, string roleCode, long expectedVersion, string correlationId, CancellationToken cancellationToken)
    {
        Calls.Add("change-role");
        RoleChange = (membership, actorUserId, roleCode, expectedVersion, correlationId, cancellationToken);
        if (MutationError is not null) throw MutationError;
        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public ValueTask DisposeAsync()
    {
        Calls.Add("dispose");
        return ValueTask.CompletedTask;
    }
}

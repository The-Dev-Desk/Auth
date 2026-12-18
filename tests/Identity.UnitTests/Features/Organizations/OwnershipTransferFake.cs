using Identity.Application.Authorization;
using Identity.Application.Features.Organizations.TransferOwnership;
using Identity.Domain;
using Identity.Domain.Memberships;
using Identity.Domain.Organizations;

namespace Identity.UnitTests.Features.Organizations;

/// <summary>Records the ownership-transfer workflow's transaction calls.</summary>
internal sealed class OwnershipTransferFake : IOwnershipTransferStore, IOwnershipTransferTransaction
{
    /// <summary>Gets the test organization identifier.</summary>
    public Guid OrganizationId { get; } = Guid.NewGuid();
    /// <summary>Gets the test actor identifier.</summary>
    public Guid ActorId { get; } = Guid.NewGuid();
    /// <summary>Gets the target user's identifier.</summary>
    public Guid TargetId { get; } = Guid.NewGuid();
    /// <summary>Gets the recorded operation names in order.</summary>
    public List<string> Calls { get; } = [];
    /// <summary>Gets the last actor lookup arguments.</summary>
    public (string Issuer, string Subject, Guid OrganizationId)? ActorRequest { get; private set; }
    /// <summary>Gets or sets the actor returned by lookup.</summary>
    public TenantActor? Actor { get; set; }
    /// <summary>Gets or sets the ownership state returned by lookup.</summary>
    public OwnershipTransferState State { get; set; }
    /// <summary>Gets or sets the target returned by lookup.</summary>
    public OwnershipTransferTarget? Target { get; set; }
    /// <summary>Gets or sets the exception thrown during completion.</summary>
    public Exception? CompletionError { get; set; }
    /// <summary>Gets the last transfer completion arguments.</summary>
    public (Guid Organization, Guid Actor, Guid Target, long ExpectedVersion, string Reason, string CorrelationId, CancellationToken Token)? Completion { get; private set; }
    /// <summary>Gets or sets the version returned after completion.</summary>
    public long StoredVersion { get; set; } = 8;

    /// <summary>Creates a fake with a permitted owner and active transfer target.</summary>
    public OwnershipTransferFake()
    {
        Actor = new TenantActor(ActorId, [PermissionCodes.Tenant.OrganizationWrite]);
        State = new OwnershipTransferState(new Organization(OrganizationId, ActorId, true),
            new Membership(Guid.NewGuid(), OrganizationId, ActorId, RoleCodes.Owner, true), 3, 4);
        Target = new OwnershipTransferTarget(new Membership(Guid.NewGuid(), OrganizationId, TargetId, RoleCodes.Member, true), 5);
    }

    /// <inheritdoc />
    public Task<IOwnershipTransferTransaction> BeginAsync(CancellationToken cancellationToken)
    {
        Calls.Add("begin");
        return Task.FromResult<IOwnershipTransferTransaction>(this);
    }

    /// <inheritdoc />
    public Task<TenantActor?> FindActorAsync(string issuer, string subject, Guid organizationId, CancellationToken cancellationToken)
    {
        Calls.Add("actor");
        ActorRequest = (issuer, subject, organizationId);
        return Task.FromResult(Actor);
    }

    /// <inheritdoc />
    public Task<OwnershipTransferState> ReadStateAsync(Guid organizationId, Guid actorUserId, CancellationToken cancellationToken)
    {
        Calls.Add("state");
        return Task.FromResult(State);
    }

    /// <inheritdoc />
    public Task<OwnershipTransferTarget?> ReadTargetAsync(Guid organizationId, Guid targetUserId, CancellationToken cancellationToken)
    {
        Calls.Add("target");
        return Task.FromResult(Target);
    }

    /// <inheritdoc />
    public Task<long> CompleteAsync(Guid organizationId, Guid actorUserId, Guid targetUserId, long expectedVersion,
        string reason, string correlationId, CancellationToken cancellationToken)
    {
        Calls.Add("complete");
        Completion = (organizationId, actorUserId, targetUserId, expectedVersion, reason, correlationId, cancellationToken);
        if (CompletionError is not null) throw CompletionError;
        return Task.FromResult(StoredVersion);
    }

    /// <inheritdoc />
    public ValueTask DisposeAsync()
    {
        Calls.Add("dispose");
        return ValueTask.CompletedTask;
    }
}

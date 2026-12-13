using Identity.Application.Authorization;
using Identity.Application.Features.Invitations.Revoke;
using Identity.Domain;

namespace Identity.UnitTests.Features.Invitations;

/// <summary>Records invitation revocation operations and permits configured failures.</summary>
internal sealed class InvitationRevocationFake : IInvitationRevocationStore, IInvitationRevocationTransaction
{
    /// <summary>The fixed reference time used by the fake.</summary>
    public static readonly DateTimeOffset Now = new(2030, 1, 2, 3, 4, 5, TimeSpan.Zero);
    /// <summary>Gets the test organization identifier.</summary>
    public Guid OrganizationId { get; } = Guid.NewGuid();
    /// <summary>Gets the test invitation identifier.</summary>
    public Guid InvitationId { get; } = Guid.NewGuid();
    /// <summary>Gets the test actor identifier.</summary>
    public Guid ActorId { get; } = Guid.NewGuid();
    /// <summary>Gets or sets the actor returned by lookup.</summary>
    public TenantActor? Actor { get; set; }
    /// <summary>Gets or sets the invitation state returned by lookup.</summary>
    public InvitationRevocationState? State { get; set; }
    /// <summary>Gets the recorded operation names in order.</summary>
    public List<string> Calls { get; } = [];
    /// <summary>Gets the cancellation tokens supplied to recorded operations.</summary>
    public List<CancellationToken> Tokens { get; } = [];
    /// <summary>Gets the last actor lookup arguments.</summary>
    public (string Issuer, string Subject, Guid OrganizationId)? ActorRequest { get; private set; }
    /// <summary>Gets the last invitation lookup arguments.</summary>
    public (Guid OrganizationId, Guid InvitationId)? ReadRequest { get; private set; }
    /// <summary>Gets the last revocation completion arguments.</summary>
    public (InvitationRevocationState State, Guid Actor, DateTimeOffset RevokedAt, string Correlation)? Completion { get; private set; }
    /// <summary>Gets or sets the operation name at which to fail.</summary>
    public string? FailureAt { get; set; }
    /// <summary>Gets or sets the exception raised at the configured operation.</summary>
    public Exception? Failure { get; set; }

    /// <summary>Creates a fake with a permitted actor and pending invitation.</summary>
    public InvitationRevocationFake()
    {
        Actor = new TenantActor(ActorId, [PermissionCodes.Tenant.InvitationWrite]);
        State = new InvitationRevocationState(InvitationId, OrganizationId, "pending", Now.AddMinutes(1), 3);
    }

    /// <inheritdoc />
    public Task<IInvitationRevocationTransaction> BeginAsync(CancellationToken cancellationToken)
    {
        Record("begin", cancellationToken);
        return Task.FromResult<IInvitationRevocationTransaction>(this);
    }

    /// <inheritdoc />
    public Task<TenantActor?> FindActorAsync(string issuer, string subject, Guid organizationId, CancellationToken cancellationToken)
    {
        Record("actor", cancellationToken);
        ActorRequest = (issuer, subject, organizationId);
        return Task.FromResult(Actor);
    }

    /// <inheritdoc />
    public Task<InvitationRevocationState?> ReadAsync(Guid organizationId, Guid invitationId, CancellationToken cancellationToken)
    {
        Record("read", cancellationToken);
        ReadRequest = (organizationId, invitationId);
        return Task.FromResult(State);
    }

    /// <inheritdoc />
    public Task CompleteAsync(InvitationRevocationState state, Guid actorUserId, DateTimeOffset revokedAt,
        string correlationId, CancellationToken cancellationToken)
    {
        Record("complete", cancellationToken);
        Completion = (state, actorUserId, revokedAt, correlationId);
        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public ValueTask DisposeAsync()
    {
        Calls.Add("dispose");
        return ValueTask.CompletedTask;
    }

    private void Record(string call, CancellationToken cancellationToken)
    {
        Calls.Add(call);
        Tokens.Add(cancellationToken);
        if (FailureAt == call) throw Failure ?? new InvalidOperationException("Missing fake failure.");
    }
}

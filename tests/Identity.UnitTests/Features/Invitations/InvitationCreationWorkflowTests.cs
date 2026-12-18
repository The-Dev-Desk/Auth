using Identity.Application.Authorization;
using Identity.Application.Features.Invitations;
using Identity.Application.Features.Invitations.Create;
using Identity.Application.Features.Invitations.Secrets;
using Identity.Domain;
using Xunit;

namespace Identity.UnitTests.Features.Invitations;

/// <summary>Verifies the invitation creation transaction workflow.</summary>
public sealed class InvitationCreationWorkflowTests
{
    private static readonly Guid OrganizationId = Guid.NewGuid();
    private static readonly Guid ActorId = Guid.NewGuid();

    /// <summary>Checks replay returns existing metadata without preparing a secret.</summary>
    /// <returns>A task representing the asynchronous operation.</returns>
    [Fact]
    public async Task ReplayedRequestDoesNotPrepareASecret()
    {
        var store = new Store();
        var expected = new InvitationMetadata(Guid.NewGuid(), "person@example.invalid", RoleCodes.Member, DateTimeOffset.UtcNow.AddDays(1), "pending", 0);
        store.Preflight.Existing = new(InvitationCreationStatus.Replayed, expected);
        var result = await Service(store).CreateAsync(Input(expected.ExpiresAt));
        Assert.Equal(InvitationCreationStatus.Replayed, result.Status);
        Assert.Equal(expected, result.Invitation);
        Assert.Equal(0, store.PrepareCalls);
        Assert.Equal(1, store.BeginCalls);
        Assert.True(store.Preflight.Disposed);
    }

    /// <summary>Checks authorization is rechecked after preparation before any commit.</summary>
    /// <returns>A task representing the asynchronous operation.</returns>
    [Fact]
    public async Task AuthorizationIsRecheckedBeforeCommittingAfterSecretPreparation()
    {
        var store = new Store();
        store.Final.Actor = new TenantActor(ActorId, []);
        var result = await Service(store).CreateAsync(Input(DateTimeOffset.UtcNow.AddDays(1)));
        Assert.Equal(InvitationCreationStatus.Forbidden, result.Status);
        Assert.Equal(1, store.PrepareCalls);
        Assert.Equal(2, store.BeginCalls);
        Assert.False(store.Final.PendingChecked);
        Assert.False(store.Final.Completed);
        Assert.True(store.Preflight.Disposed);
        Assert.True(store.Final.Disposed);
    }

    /// <summary>Checks an existing pending invitation prevents creation.</summary>
    /// <returns>A task representing the asynchronous operation.</returns>
    [Fact]
    public async Task PendingInvitationDoesNotCommitCreation()
    {
        var store = new Store();
        store.Final.Pending = true;
        var result = await Service(store).CreateAsync(Input(DateTimeOffset.UtcNow.AddDays(1)));
        Assert.Equal(InvitationCreationStatus.AlreadyPending, result.Status);
        Assert.True(store.Final.PendingChecked);
        Assert.False(store.Final.Completed);
        Assert.True(store.Final.Disposed);
    }

    /// <summary>Checks membership is rechecked after preparation under the final transaction.</summary>
    /// <returns>A task representing the asynchronous operation.</returns>
    [Fact]
    public async Task ActiveMemberCannotBeInvitedEvenWhenMembershipAppearsAfterPreflight()
    {
        var store = new Store();
        store.Final.Member = true;
        var result = await Service(store).CreateAsync(Input(DateTimeOffset.UtcNow.AddDays(1)));
        Assert.Equal(InvitationCreationStatus.AlreadyMember, result.Status);
        Assert.False(store.Final.Completed);
    }

    /// <summary>Checks creation commits using the rechecked actor and prepared secret material.</summary>
    /// <returns>A task representing the asynchronous operation.</returns>
    [Fact]
    public async Task NewInvitationCommitsWithRecheckedActorAndPreparedMaterial()
    {
        var store = new Store();
        var result = await Service(store).CreateAsync(Input(DateTimeOffset.UtcNow.AddDays(1)));
        Assert.Equal(InvitationCreationStatus.Created, result.Status);
        Assert.True(store.Final.PendingChecked);
        Assert.Equal(ActorId, store.Final.CompletedActor);
        Assert.Same(store.Material, store.Final.Material);
        Assert.True(store.Final.Disposed);
    }

    private static CreateInvitationService Service(Store store) => new(store, TimeProvider.System);
    private static CreateInvitationInput Input(DateTimeOffset expires) =>
        new("issuer", "subject", OrganizationId, "person@example.invalid", RoleCodes.Member, expires, "key", "test");

    private sealed class Store : IInvitationCreationStore
    {
        /// <summary>Gets the preflight transaction.</summary>
        public Transaction Preflight { get; } = new();
        /// <summary>Gets the final transaction.</summary>
        public Transaction Final { get; } = new();
        /// <summary>Gets the prepared invitation material.</summary>
        public PreparedInvitation Material { get; } = new(Guid.NewGuid(), Guid.NewGuid(), new byte[32], new ProtectedInvitationSecret("v", new byte[12], new byte[32], new byte[16]));
        /// <summary>Gets the number of transaction requests.</summary>
        public int BeginCalls { get; private set; }
        /// <summary>Gets the number of secret preparations.</summary>
        public int PrepareCalls { get; private set; }
        /// <inheritdoc />
        public Task<IInvitationCreationTransaction> BeginAsync(CreateInvitationInput input, string normalizedEmail, CancellationToken cancellationToken) =>
            Task.FromResult<IInvitationCreationTransaction>(++BeginCalls == 1 ? Preflight : Final);
        /// <inheritdoc />
        public Task<PreparedInvitation> PrepareAsync(Guid organizationId, CancellationToken cancellationToken)
        {
            Assert.True(Preflight.Disposed);
            PrepareCalls++;
            return Task.FromResult(Material);
        }
    }

    private sealed class Transaction : IInvitationCreationTransaction
    {
        /// <summary>Gets or sets the actor returned by lookup.</summary>
        public TenantActor? Actor { get; set; } = new(ActorId, [.. DefaultRolePermissions.Catalog[RoleCodes.Owner]]);
        /// <summary>Gets or sets an existing invitation result.</summary>
        public InvitationCreationResult? Existing { get; set; }
        /// <summary>Gets or sets whether an invitation is pending.</summary>
        public bool Pending { get; set; }
        /// <summary>Gets or sets whether the recipient is an active member.</summary>
        public bool Member { get; set; }
        /// <summary>Gets whether pending invitations were checked.</summary>
        public bool PendingChecked { get; private set; }
        /// <summary>Gets whether completion was called.</summary>
        public bool Completed { get; private set; }
        /// <summary>Gets whether the transaction was disposed.</summary>
        public bool Disposed { get; private set; }
        /// <summary>Gets the actor identifier passed to completion.</summary>
        public Guid CompletedActor { get; private set; }
        /// <summary>Gets the material passed to completion.</summary>
        public PreparedInvitation? Material { get; private set; }
        /// <inheritdoc />
        public Task<TenantActor?> FindActorAsync(CancellationToken cancellationToken) => Task.FromResult(Actor);
        /// <inheritdoc />
        public Task<IReadOnlyList<string>> ReadRolePermissionsAsync(CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<string>>([.. DefaultRolePermissions.Catalog[RoleCodes.Member]]);
        /// <inheritdoc />
        public Task<InvitationCreationResult?> FindExistingAsync(CancellationToken cancellationToken) => Task.FromResult(Existing);
        /// <inheritdoc />
        public Task<bool> IsActiveMemberAsync(CancellationToken cancellationToken) => Task.FromResult(Member);
        /// <inheritdoc />
        public Task<bool> ExpireAndCheckPendingAsync(CancellationToken cancellationToken)
        {
            PendingChecked = true;
            return Task.FromResult(Pending);
        }

        /// <inheritdoc />
        public Task<InvitationCreationResult> CompleteAsync(Guid actorUserId, PreparedInvitation material, CancellationToken cancellationToken)
        {
            Completed = true;
            CompletedActor = actorUserId;
            Material = material;
            return Task.FromResult(new InvitationCreationResult(InvitationCreationStatus.Created));
        }

        /// <inheritdoc />
        public ValueTask DisposeAsync()
        {
            Disposed = true;
            return ValueTask.CompletedTask;
        }
    }
}

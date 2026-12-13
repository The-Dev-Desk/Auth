using Identity.Application.Authorization;
using Identity.Application.Features.Users.Update;
using Identity.Domain;
using Xunit;

namespace Identity.UnitTests.Features.Users;

/// <summary>Verifies tenant user update decisions and transaction behavior.</summary>
public sealed class UpdateTenantUserServiceTests
{
    private static readonly Guid OrganizationId = Guid.NewGuid();
    private static readonly Guid UserId = Guid.NewGuid();
    private static readonly Guid ActorId = Guid.NewGuid();

    /// <summary>Checks update uses locked state and commits a trimmed display name.</summary>
    [Fact]
    public async Task UpdateChecksLockedStateAndCommitsTrimmedName()
    {
        var transaction = new Transaction();
        var result = await Service(transaction).UpdateAsync("issuer", "subject", OrganizationId, UserId, "  New Name  ", 3, "test");
        Assert.Equal(TenantUserUpdateStatus.Updated, result.Status);
        Assert.Equal("New Name", result.User!.DisplayName);
        Assert.Equal(4, result.User.Version);
        Assert.Equal((OrganizationId, UserId, ActorId, "New Name", 3L, "test"), transaction.Completed);
        Assert.True(transaction.Disposed);
    }

    /// <summary>Checks an unchanged name returns without committing.</summary>
    [Fact]
    public async Task UnchangedNameDoesNotCommit()
    {
        var transaction = new Transaction();
        var result = await Service(transaction).UpdateAsync("issuer", "subject", OrganizationId, UserId, "Old", 3, "test");
        Assert.Equal(TenantUserUpdateStatus.Unchanged, result.Status);
        Assert.Equal(3, result.User!.Version);
        Assert.Null(transaction.Completed);
        Assert.True(transaction.Disposed);
    }

    /// <summary>Checks rejected user updates do not commit.</summary>
    /// <param name="scenario">The actor, user, or version failure to exercise.</param>
    /// <param name="expected">The expected update status.</param>
    [Theory]
    [InlineData("actor", TenantUserUpdateStatus.Inaccessible)]
    [InlineData("permission", TenantUserUpdateStatus.Forbidden)]
    [InlineData("user", TenantUserUpdateStatus.Inaccessible)]
    [InlineData("version", TenantUserUpdateStatus.PreconditionFailed)]
    public async Task RejectedChangesDoNotCommit(string scenario, TenantUserUpdateStatus expected)
    {
        var transaction = new Transaction();
        if (scenario == "actor") transaction.Actor = null;
        if (scenario == "permission") transaction.Actor = new TenantActor(ActorId, []);
        if (scenario == "user") transaction.User = null;
        var result = await Service(transaction).UpdateAsync("issuer", "subject", OrganizationId, UserId, "New", scenario == "version" ? 2 : 3, "test");
        Assert.Equal(expected, result.Status);
        Assert.Null(result.User);
        Assert.Null(transaction.Completed);
        Assert.True(transaction.Disposed);
        if (scenario is "actor" or "permission") Assert.False(transaction.ReadCalled);
    }

    private static UpdateTenantUserService Service(Transaction transaction) => new(new Store(transaction));

    private sealed class Store(Transaction transaction) : ITenantUserUpdateStore
    {
        /// <inheritdoc />
        public Task<ITenantUserUpdateTransaction> BeginAsync(CancellationToken cancellationToken) => Task.FromResult<ITenantUserUpdateTransaction>(transaction);
    }

    private sealed class Transaction : ITenantUserUpdateTransaction
    {
        /// <summary>Gets or sets the actor returned by lookup.</summary>
        public TenantActor? Actor { get; set; } = new(ActorId, [PermissionCodes.Tenant.UserWrite]);
        /// <summary>Gets or sets the user returned by lookup.</summary>
        public TenantUserUpdateState? User { get; set; } = new(UserId, "Old", "user@example.invalid", "active", 3);
        /// <summary>Gets the recorded completion arguments.</summary>
        public (Guid Organization, Guid User, Guid Actor, string Name, long Version, string Correlation)? Completed { get; private set; }
        /// <summary>Gets whether user lookup was called.</summary>
        public bool ReadCalled { get; private set; }
        /// <summary>Gets whether the transaction was disposed.</summary>
        public bool Disposed { get; private set; }

        /// <inheritdoc />
        public Task<TenantActor?> FindActorAsync(string issuer, string subject, Guid organizationId, CancellationToken cancellationToken) => Task.FromResult(Actor);
        /// <inheritdoc />
        public Task<TenantUserUpdateState?> ReadAsync(Guid organizationId, Guid userId, CancellationToken cancellationToken)
        {
            ReadCalled = true;
            return Task.FromResult(User);
        }

        /// <inheritdoc />
        public Task CompleteAsync(Guid organizationId, Guid userId, Guid actorUserId, string displayName, long expectedVersion,
            string correlationId, CancellationToken cancellationToken)
        {
            Completed = (organizationId, userId, actorUserId, displayName, expectedVersion, correlationId);
            return Task.CompletedTask;
        }

        /// <inheritdoc />
        public ValueTask DisposeAsync()
        {
            Disposed = true;
            return ValueTask.CompletedTask;
        }
    }
}

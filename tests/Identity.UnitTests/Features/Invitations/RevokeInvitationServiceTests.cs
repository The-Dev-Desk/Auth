using Identity.Application.Authorization;
using Identity.Application.Features.Invitations.Revoke;
using Identity.Domain;
using Xunit;

namespace Identity.UnitTests.Features.Invitations;

/// <summary>Verifies invitation revocation decisions, transactions, and failures.</summary>
public sealed class RevokeInvitationServiceTests
{
    /// <summary>Checks a valid request completes in one transaction using the captured time and cancellation token.</summary>
    /// <returns>A task representing the asynchronous operation.</returns>
    [Fact]
    public async Task ValidRequestCompletesUnderOneTransactionWithCapturedTimeAndCancellation()
    {
        var fake = new InvitationRevocationFake();
        var clock = new FixedClock();
        using var cancellation = new CancellationTokenSource();
        var result = await new RevokeInvitationService(fake, clock).RevokeAsync("issuer", "subject", fake.OrganizationId,
            fake.InvitationId, 3, "correlation", cancellation.Token);

        Assert.Equal(InvitationRevocationStatus.Revoked, result.Status);
        Assert.Equal(4, result.Version);
        Assert.Equal(("issuer", "subject", fake.OrganizationId), fake.ActorRequest);
        Assert.Equal((fake.OrganizationId, fake.InvitationId), fake.ReadRequest);
        Assert.Equal((fake.State!, fake.ActorId, InvitationRevocationFake.Now, "correlation"), fake.Completion);
        Assert.Equal(["begin", "actor", "read", "complete", "dispose"], fake.Calls);
        Assert.All(fake.Tokens, token => Assert.Equal(cancellation.Token, token));
        Assert.Equal(1, clock.Calls);
    }

    /// <summary>Checks rejection decisions preserve operation order without completing revocation.</summary>
    /// <param name="scenario">The actor or invitation state to exercise.</param>
    /// <param name="expected">The expected status.</param>
    /// <param name="expectedCalls">The comma-separated expected operation order.</param>
    /// <param name="clockCalls">The expected number of clock reads.</param>
    /// <returns>A task representing the asynchronous operation.</returns>
    [Theory]
    [InlineData("actor", InvitationRevocationStatus.Inaccessible, "begin,actor,dispose", 0)]
    [InlineData("forbidden", InvitationRevocationStatus.Forbidden, "begin,actor,dispose", 0)]
    [InlineData("permission-case", InvitationRevocationStatus.Forbidden, "begin,actor,dispose", 0)]
    [InlineData("missing", InvitationRevocationStatus.Inaccessible, "begin,actor,read,dispose", 0)]
    [InlineData("stale-revoked", InvitationRevocationStatus.PreconditionFailed, "begin,actor,read,dispose", 0)]
    [InlineData("revoked", InvitationRevocationStatus.AlreadyRevoked, "begin,actor,read,dispose", 0)]
    [InlineData("accepted", InvitationRevocationStatus.NotPending, "begin,actor,read,dispose", 1)]
    [InlineData("unknown", InvitationRevocationStatus.NotPending, "begin,actor,read,dispose", 1)]
    [InlineData("expired", InvitationRevocationStatus.NotPending, "begin,actor,read,dispose", 1)]
    [InlineData("expiration-boundary", InvitationRevocationStatus.NotPending, "begin,actor,read,dispose", 1)]
    public async Task RejectedRequestsPreserveDecisionOrderAndDoNotComplete(string scenario, InvitationRevocationStatus expected,
        string expectedCalls, int clockCalls)
    {
        var fake = new InvitationRevocationFake();
        var clock = new FixedClock();
        switch (scenario)
        {
            case "actor": fake.Actor = null; break;
            case "forbidden": fake.Actor = new TenantActor(fake.ActorId, []); break;
            case "permission-case": fake.Actor = new TenantActor(fake.ActorId, [PermissionCodes.Tenant.InvitationWrite.ToUpperInvariant()]); break;
            case "missing": fake.State = null; break;
            case "stale-revoked": fake.State = fake.State! with { Status = "revoked", Version = 4, ExpiresAt = InvitationRevocationFake.Now.AddMinutes(-1) }; break;
            case "revoked": fake.State = fake.State! with { Status = "revoked", ExpiresAt = InvitationRevocationFake.Now.AddMinutes(-1) }; break;
            case "accepted": fake.State = fake.State! with { Status = "accepted" }; break;
            case "unknown": fake.State = fake.State! with { Status = "unexpected" }; break;
            case "expired": fake.State = fake.State! with { ExpiresAt = InvitationRevocationFake.Now.AddTicks(-1) }; break;
            case "expiration-boundary": fake.State = fake.State! with { ExpiresAt = InvitationRevocationFake.Now }; break;
        }

        var result = await new RevokeInvitationService(fake, clock).RevokeAsync("issuer", "subject", fake.OrganizationId,
            fake.InvitationId, 3, "correlation");

        Assert.Equal(expected, result.Status);
        Assert.Equal(expected == InvitationRevocationStatus.AlreadyRevoked ? 3 : null, result.Version);
        Assert.Equal(expectedCalls.Split(','), fake.Calls);
        Assert.Null(fake.Completion);
        Assert.Equal(clockCalls, clock.Calls);
    }

    /// <summary>Checks version overflow and clock failures dispose without completing.</summary>
    /// <returns>A task representing the asynchronous operation.</returns>
    [Fact]
    public async Task OverflowAndClockFailuresDisposeWithoutCompleting()
    {
        var overflow = new InvitationRevocationFake();
        overflow.State = overflow.State! with { Version = long.MaxValue };
        await Assert.ThrowsAsync<OverflowException>(() => new RevokeInvitationService(overflow, new FixedClock()).RevokeAsync(
            "issuer", "subject", overflow.OrganizationId, overflow.InvitationId, long.MaxValue, "correlation"));
        Assert.Equal(["begin", "actor", "read", "dispose"], overflow.Calls);
        Assert.Null(overflow.Completion);

        var fake = new InvitationRevocationFake();
        var failure = new InvalidOperationException("clock failed");
        var clock = new FixedClock { Failure = failure };
        var thrown = await Assert.ThrowsAsync<InvalidOperationException>(() => new RevokeInvitationService(fake, clock).RevokeAsync(
            "issuer", "subject", fake.OrganizationId, fake.InvitationId, 3, "correlation"));
        Assert.Same(failure, thrown);
        Assert.Equal(["begin", "actor", "read", "dispose"], fake.Calls);
        Assert.Null(fake.Completion);
    }

    /// <summary>Checks store failures propagate and started transactions are disposed.</summary>
    /// <param name="failureAt">The operation that fails.</param>
    /// <param name="expectedCalls">The comma-separated expected operation order.</param>
    /// <returns>A task representing the asynchronous operation.</returns>
    [Theory]
    [InlineData("begin", "begin")]
    [InlineData("actor", "begin,actor,dispose")]
    [InlineData("read", "begin,actor,read,dispose")]
    [InlineData("complete", "begin,actor,read,complete,dispose")]
    public async Task TransactionFailuresPropagateAndDisposeWhenStarted(string failureAt, string expectedCalls)
    {
        var failure = new InvalidOperationException("persistence failed");
        var fake = new InvitationRevocationFake { FailureAt = failureAt, Failure = failure };
        var thrown = await Assert.ThrowsAsync<InvalidOperationException>(() => new RevokeInvitationService(fake, new FixedClock()).RevokeAsync(
            "issuer", "subject", fake.OrganizationId, fake.InvitationId, 3, "correlation"));

        Assert.Same(failure, thrown);
        Assert.Equal(expectedCalls.Split(','), fake.Calls);
    }

    /// <summary>Checks cancellation propagates through the transaction and triggers disposal.</summary>
    /// <returns>A task representing the asynchronous operation.</returns>
    [Fact]
    public async Task CancellationPropagatesAndDisposesTheTransaction()
    {
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();
        var failure = new OperationCanceledException(cancellation.Token);
        var fake = new InvitationRevocationFake { FailureAt = "read", Failure = failure };
        var thrown = await Assert.ThrowsAnyAsync<OperationCanceledException>(() => new RevokeInvitationService(fake, new FixedClock()).RevokeAsync(
            "issuer", "subject", fake.OrganizationId, fake.InvitationId, 3, "correlation", cancellation.Token));

        Assert.Same(failure, thrown);
        Assert.Equal(cancellation.Token, thrown.CancellationToken);
        Assert.All(fake.Tokens, token => Assert.Equal(cancellation.Token, token));
        Assert.Equal(["begin", "actor", "read", "dispose"], fake.Calls);
    }

    /// <summary>Checks invalid arguments throw synchronously before transaction creation.</summary>
    [Fact]
    public void InvalidInputThrowsSynchronouslyBeforeStartingTransaction()
    {
        var fake = new InvitationRevocationFake();
        var service = new RevokeInvitationService(fake, new FixedClock());
        Assert.Throws<ArgumentException>(() => { _ = service.RevokeAsync("", "subject", fake.OrganizationId, fake.InvitationId, 3, "correlation"); });
        Assert.Throws<ArgumentException>(() => { _ = service.RevokeAsync("issuer", "subject", Guid.Empty, fake.InvitationId, 3, "correlation"); });
        Assert.Throws<ArgumentException>(() => { _ = service.RevokeAsync("issuer", "subject", fake.OrganizationId, Guid.Empty, 3, "correlation"); });
        Assert.Throws<ArgumentOutOfRangeException>(() => { _ = service.RevokeAsync("issuer", "subject", fake.OrganizationId, fake.InvitationId, -1, "correlation"); });
        Assert.Empty(fake.Calls);
    }

    private sealed class FixedClock : TimeProvider
    {
        /// <summary>Gets the number of clock reads.</summary>
        public int Calls { get; private set; }
        /// <summary>Gets or sets the exception thrown by clock reads.</summary>
        public Exception? Failure { get; set; }

        /// <inheritdoc />
        public override DateTimeOffset GetUtcNow()
        {
            Calls++;
            if (Failure is not null) throw Failure;
            return InvitationRevocationFake.Now;
        }
    }
}

using Identity.Application.Authorization;
using Identity.Application.Features.Organizations.TransferOwnership;
using Identity.Domain;
using Identity.Domain.Memberships;
using Xunit;

namespace Identity.UnitTests.Features.Organizations;

/// <summary>Verifies ownership transfer authorization, state, and transaction handling.</summary>
public sealed class OwnershipTransferServiceTests
{
    private static readonly string[] TransferCalls = ["begin", "actor", "state", "target", "complete", "dispose"];
    private static readonly string[] TransferWithoutMutationCalls = ["begin", "actor", "state", "target", "dispose"];

    /// <summary>Checks null input is rejected before opening a transaction.</summary>
    /// <returns>A task representing the asynchronous operation.</returns>
    [Fact]
    public async Task NullInputIsRejectedBeforeOpeningTransaction()
    {
        var fake = new OwnershipTransferFake();
        await Assert.ThrowsAsync<ArgumentNullException>(async () => await new OwnershipTransferService(fake).TransferAsync(null!));
        Assert.Empty(fake.Calls);
    }

    /// <summary>Checks invalid transfer fields preserve their parameter names and do not open a transaction.</summary>
    /// <param name="field">The invalid input field.</param>
    /// <param name="message">The expected validation message.</param>
    [Theory]
    [InlineData("organizationId", "The organization ID must not be empty.")]
    [InlineData("targetUserId", "The target user ID must not be empty.")]
    [InlineData("reason", "The reason must contain 1 to 1000 non-control characters.")]
    public void InvalidTransferFieldsAreRejectedBeforeOpeningTransaction(string field, string message)
    {
        var fake = new OwnershipTransferFake();
        var input = new TransferOwnershipInput("issuer", "subject", fake.OrganizationId, fake.TargetId, 0, "reason", "test");
        input = field switch
        {
            "organizationId" => input with { OrganizationId = Guid.Empty },
            "targetUserId" => input with { TargetUserId = Guid.Empty },
            "reason" => input with { Reason = " " },
            _ => throw new InvalidOperationException("Unknown test field.")
        };

        var error = Assert.Throws<ArgumentException>(() => { _ = new OwnershipTransferService(fake).TransferAsync(input); });
        Assert.Equal(field, error.ParamName);
        Assert.StartsWith(message, error.Message);
        Assert.Empty(fake.Calls);
    }

    /// <summary>Checks transfer validation preserves the order of field checks.</summary>
    [Fact]
    public void TransferValidationPreservesFieldPrecedence()
    {
        var fake = new OwnershipTransferFake();
        var service = new OwnershipTransferService(fake);
        var input = new TransferOwnershipInput("issuer", "subject", Guid.Empty, Guid.Empty, -1, " ", "test");

        Assert.Equal("organizationId", Assert.Throws<ArgumentException>(() => { _ = service.TransferAsync(input); }).ParamName);
        input = input with { OrganizationId = fake.OrganizationId };
        Assert.Equal("targetUserId", Assert.Throws<ArgumentException>(() => { _ = service.TransferAsync(input); }).ParamName);
        input = input with { TargetUserId = fake.TargetId };
        Assert.Equal("expectedVersion", Assert.Throws<ArgumentOutOfRangeException>(() => { _ = service.TransferAsync(input); }).ParamName);
        input = input with { ExpectedVersion = 0 };
        Assert.Equal("reason", Assert.Throws<ArgumentException>(() => { _ = service.TransferAsync(input); }).ParamName);
        Assert.Empty(fake.Calls);
    }

    /// <summary>Checks successful transfer uses locked state and returns the persisted version.</summary>
    /// <returns>A task representing the asynchronous operation.</returns>
    [Fact]
    public async Task SuccessfulTransferCoordinatesLockedStateAndReturnsStoredVersion()
    {
        var fake = new OwnershipTransferFake();
        using var cancellation = new CancellationTokenSource();
        var result = await new OwnershipTransferService(fake).TransferAsync(new("issuer", "subject", fake.OrganizationId, fake.TargetId,
            3, "  approved  ", "correlation"), cancellation.Token);

        Assert.Equal(new OwnershipTransferResult(OwnershipTransferStatus.Transferred, 8), result);
        Assert.Equal(("issuer", "subject", fake.OrganizationId), fake.ActorRequest);
        Assert.Equal(TransferCalls, fake.Calls);
        Assert.Equal((fake.OrganizationId, fake.ActorId, fake.TargetId, 3L, "approved", "correlation", cancellation.Token), fake.Completion);
        Assert.Equal(fake.ActorId, fake.State.Organization.OwnerUserId);
        Assert.Equal(RoleCodes.Owner, fake.State.Owner.RoleCode);
        Assert.Equal(RoleCodes.Member, fake.Target!.Membership.RoleCode);
    }

    /// <summary>Checks rejected transfers stop before mutation and dispose the transaction.</summary>
    /// <param name="scenario">The rejection scenario.</param>
    /// <param name="expected">The expected transfer status.</param>
    /// <param name="calls">The comma-separated expected operation order.</param>
    /// <returns>A task representing the asynchronous operation.</returns>
    [Theory]
    [InlineData("inaccessible", OwnershipTransferStatus.Inaccessible, "begin,actor,dispose")]
    [InlineData("forbidden", OwnershipTransferStatus.Forbidden, "begin,actor,state,dispose")]
    [InlineData("version", OwnershipTransferStatus.PreconditionFailed, "begin,actor,state,dispose")]
    [InlineData("same-owner", OwnershipTransferStatus.AlreadyOwner, "begin,actor,state,dispose")]
    [InlineData("missing-target", OwnershipTransferStatus.InvalidTarget, "begin,actor,state,target,dispose")]
    [InlineData("inactive-target", OwnershipTransferStatus.InvalidTarget, "begin,actor,state,target,dispose")]
    public async Task RejectedTransferStopsBeforeMutationAndDisposesTransaction(string scenario, OwnershipTransferStatus expected, string calls)
    {
        var fake = new OwnershipTransferFake();
        var target = fake.TargetId;
        var version = 3L;
        switch (scenario)
        {
            case "inaccessible": fake.Actor = null; break;
            case "forbidden": fake.Actor = new TenantActor(fake.ActorId, []); break;
            case "version": version = 2; break;
            case "same-owner": target = fake.ActorId; break;
            case "missing-target": fake.Target = null; break;
            case "inactive-target":
                fake.Target = new OwnershipTransferTarget(new Membership(Guid.NewGuid(), fake.OrganizationId, fake.TargetId, RoleCodes.Member, false), 5);
                break;
        }

        var result = await new OwnershipTransferService(fake).TransferAsync(new("issuer", "subject", fake.OrganizationId, target, version, "reason", "test"));

        Assert.Equal(expected, result.Status);
        Assert.Equal(calls.Split(','), fake.Calls);
        Assert.Null(fake.Completion);
    }

    /// <summary>Checks version overflow is rejected before mutation.</summary>
    /// <param name="version">The version field to overflow.</param>
    /// <returns>A task representing the asynchronous operation.</returns>
    [Theory]
    [InlineData("organization")]
    [InlineData("owner")]
    [InlineData("target")]
    public async Task OverflowIsRejectedBeforeMutation(string version)
    {
        var fake = new OwnershipTransferFake();
        fake.State = fake.State with
        {
            OrganizationVersion = version == "organization" ? long.MaxValue : 3,
            OwnerVersion = version == "owner" ? long.MaxValue : 4
        };
        if (version == "target") fake.Target = fake.Target! with { Version = long.MaxValue };

        await Assert.ThrowsAsync<OverflowException>(() => new OwnershipTransferService(fake).TransferAsync(new("issuer", "subject", fake.OrganizationId,
            fake.TargetId, fake.State.OrganizationVersion, "reason", "test")));

        Assert.Equal(TransferWithoutMutationCalls, fake.Calls);
        Assert.Null(fake.Completion);
    }

    /// <summary>Checks persistence failure propagates and disposes the transaction.</summary>
    /// <returns>A task representing the asynchronous operation.</returns>
    [Fact]
    public async Task PersistenceFailureIsSurfacedAndTransactionIsDisposed()
    {
        var fake = new OwnershipTransferFake { CompletionError = new InvalidOperationException("audit failed") };

        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => new OwnershipTransferService(fake).TransferAsync(new("issuer", "subject",
            fake.OrganizationId, fake.TargetId, 3, "reason", "test")));

        Assert.Equal("audit failed", error.Message);
        Assert.Equal(TransferCalls, fake.Calls);
    }
}

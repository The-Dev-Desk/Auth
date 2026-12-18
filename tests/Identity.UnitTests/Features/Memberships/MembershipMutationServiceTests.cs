using Identity.Application.Authorization;
using Identity.Application.Features.Memberships;
using Identity.Application.Features.Memberships.ChangeRole;
using Identity.Application.Features.Memberships.Remove;
using Identity.Domain;
using Identity.Domain.Memberships;
using Xunit;

namespace Identity.UnitTests.Features.Memberships;

/// <summary>Verifies membership removal and role change service workflows.</summary>
public sealed class MembershipMutationServiceTests
{
    private static readonly string[] RemovalCalls = ["begin", "actor", "membership", "owner", "remove", "dispose"];
    private static readonly string[] RoleChangeCalls = ["begin", "actor", "membership", "role-permissions", "change-role", "dispose"];
    private static readonly string[] RoleChangeWithoutMutationCalls = ["begin", "actor", "membership", "role-permissions", "dispose"];

    /// <summary>Checks null inputs are rejected before opening a transaction.</summary>
    /// <returns>A task representing the asynchronous operation.</returns>
    [Fact]
    public async Task NullInputsAreRejectedBeforeOpeningTransaction()
    {
        var fake = new MembershipMutationFake();
        await Assert.ThrowsAsync<ArgumentNullException>(async () => await new RemoveMembershipService(fake).RemoveAsync(null!));
        await Assert.ThrowsAsync<ArgumentNullException>(async () => await new ChangeMembershipRoleService(fake).ChangeAsync(null!));
        Assert.Empty(fake.Calls);
    }

    /// <summary>Checks both mutation services reject invalid shared inputs before store access.</summary>
    /// <param name="field">The input field to invalidate.</param>
    /// <returns>A task representing the asynchronous operation.</returns>
    [Theory]
    [InlineData("issuer")]
    [InlineData("subject")]
    [InlineData("organizationId")]
    [InlineData("membershipId")]
    [InlineData("expectedVersion")]
    public async Task InvalidSharedInputsAreRejectedByBothMutations(string field)
    {
        var fake = new MembershipMutationFake();
        var issuer = field == "issuer" ? "" : "issuer";
        var subject = field == "subject" ? "" : "subject";
        var organizationId = field == "organizationId" ? Guid.Empty : fake.OrganizationId;
        var membershipId = field == "membershipId" ? Guid.Empty : fake.MemberId;
        var version = field == "expectedVersion" ? -1 : 0;

        var removal = await Assert.ThrowsAnyAsync<ArgumentException>(async () => await new RemoveMembershipService(fake)
            .RemoveAsync(new(issuer, subject, organizationId, membershipId, version, "test")));
        var roleChange = await Assert.ThrowsAnyAsync<ArgumentException>(async () => await new ChangeMembershipRoleService(fake)
            .ChangeAsync(new(issuer, subject, organizationId, membershipId, RoleCodes.Member, version, "test")));

        Assert.Equal(field, removal.ParamName);
        Assert.Equal(field, roleChange.ParamName);
        Assert.Empty(fake.Calls);
    }

    /// <summary>Checks role validation takes precedence over version validation.</summary>
    /// <returns>A task representing the asynchronous operation.</returns>
    [Fact]
    public async Task RoleValidationPrecedesVersionValidation()
    {
        var fake = new MembershipMutationFake();
        var error = await Assert.ThrowsAsync<ArgumentException>(async () => await new ChangeMembershipRoleService(fake)
            .ChangeAsync(new("issuer", "subject", fake.OrganizationId, fake.MemberId, "unknown", -1, "test")));
        Assert.Equal("roleCode", error.ParamName);
        Assert.Empty(fake.Calls);
    }

    /// <summary>Checks rejected removal scenarios do not mutate membership.</summary>
    /// <param name="scenario">The rejection scenario.</param>
    /// <param name="expected">The expected removal status.</param>
    /// <param name="calls">The comma-separated expected operation order.</param>
    /// <returns>A task representing the asynchronous operation.</returns>
    [Theory]
    [InlineData("inaccessible", MembershipRemovalStatus.Inaccessible, "begin,actor,dispose")]
    [InlineData("forbidden", MembershipRemovalStatus.Forbidden, "begin,actor,dispose")]
    [InlineData("missing", MembershipRemovalStatus.Inaccessible, "begin,actor,membership,dispose")]
    [InlineData("version", MembershipRemovalStatus.PreconditionFailed, "begin,actor,membership,dispose")]
    [InlineData("owner", MembershipRemovalStatus.OwnerRemovalProhibited, "begin,actor,membership,owner,dispose")]
    public async Task RemovalRejectsBeforeMutation(string scenario, MembershipRemovalStatus expected, string calls)
    {
        var fake = new MembershipMutationFake();
        var version = 3L;
        switch (scenario)
        {
            case "inaccessible": fake.Actor = null; break;
            case "forbidden": fake.Actor = new TenantActor(fake.ActorId, []); break;
            case "missing": fake.State = null; break;
            case "version": version = 2; break;
            case "owner": fake.OwnerId = fake.UserId; break;
        }

        var result = await new RemoveMembershipService(fake).RemoveAsync(new("issuer", "subject", fake.OrganizationId, fake.MemberId, version, "test"));

        Assert.Equal(expected, result);
        Assert.Equal(calls.Split(','), fake.Calls);
        Assert.Null(fake.Removal);
    }

    /// <summary>Checks removal uses locked state, propagates cancellation, and disposes the transaction.</summary>
    /// <returns>A task representing the asynchronous operation.</returns>
    [Fact]
    public async Task RemovalUsesLockedDomainStateAndDisposesTransaction()
    {
        var fake = new MembershipMutationFake();
        using var cancellation = new CancellationTokenSource();

        var result = await new RemoveMembershipService(fake).RemoveAsync(new("issuer", "subject", fake.OrganizationId, fake.MemberId, 3, "test"), cancellation.Token);

        Assert.Equal(MembershipRemovalStatus.Removed, result);
        Assert.Equal(("issuer", "subject", fake.OrganizationId), fake.ActorRequest);
        Assert.Equal(RemovalCalls, fake.Calls);
        Assert.Equal((fake.State!.Membership, fake.ActorId, 3L, "test", cancellation.Token), fake.Removal);
    }

    /// <summary>Checks rejected or unchanged role changes do not mutate membership.</summary>
    /// <param name="scenario">The role change scenario.</param>
    /// <param name="expected">The expected role change status.</param>
    /// <param name="calls">The comma-separated expected operation order.</param>
    /// <returns>A task representing the asynchronous operation.</returns>
    [Theory]
    [InlineData("inaccessible", MembershipRoleChangeStatus.Inaccessible, "begin,actor,dispose")]
    [InlineData("forbidden", MembershipRoleChangeStatus.Forbidden, "begin,actor,dispose")]
    [InlineData("missing", MembershipRoleChangeStatus.Inaccessible, "begin,actor,membership,dispose")]
    [InlineData("version", MembershipRoleChangeStatus.PreconditionFailed, "begin,actor,membership,dispose")]
    [InlineData("owner-role", MembershipRoleChangeStatus.OwnerRoleReserved, "begin,actor,membership,dispose")]
    [InlineData("owner-membership", MembershipRoleChangeStatus.OwnerMembershipProtected, "begin,actor,membership,dispose")]
    [InlineData("grants", MembershipRoleChangeStatus.Forbidden, "begin,actor,membership,role-permissions,dispose")]
    [InlineData("unchanged", MembershipRoleChangeStatus.Unchanged, "begin,actor,membership,role-permissions,dispose")]
    public async Task RoleChangeRejectsOrReturnsUnchangedBeforeMutation(string scenario, MembershipRoleChangeStatus expected, string calls)
    {
        var fake = new MembershipMutationFake();
        var version = 3L;
        var role = RoleCodes.Admin;
        switch (scenario)
        {
            case "inaccessible": fake.Actor = null; break;
            case "forbidden": fake.Actor = new TenantActor(fake.ActorId, []); break;
            case "missing": fake.State = null; break;
            case "version": version = 2; break;
            case "owner-role": role = RoleCodes.Owner; break;
            case "owner-membership": fake.State = new MembershipState(new Membership(fake.MemberId, fake.OrganizationId, fake.UserId, RoleCodes.Owner, true), 3); break;
            case "grants": fake.RolePermissions = [PermissionCodes.Tenant.OrganizationWrite]; break;
            case "unchanged": role = RoleCodes.Member; break;
        }

        var result = await new ChangeMembershipRoleService(fake).ChangeAsync(new("issuer", "subject", fake.OrganizationId, fake.MemberId, role, version, "test"));

        Assert.Equal(expected, result.Status);
        if (scenario == "unchanged") Assert.Equal(3, result.Version);
        Assert.Equal(calls.Split(','), fake.Calls);
        Assert.Null(fake.RoleChange);
    }

    /// <summary>Checks role changes use current grants and locked membership state.</summary>
    /// <returns>A task representing the asynchronous operation.</returns>
    [Fact]
    public async Task RoleChangeUsesCurrentGrantsAndLockedState()
    {
        var fake = new MembershipMutationFake();
        using var cancellation = new CancellationTokenSource();

        var result = await new ChangeMembershipRoleService(fake).ChangeAsync(new("issuer", "subject", fake.OrganizationId, fake.MemberId,
            RoleCodes.Admin, 3, "test"), cancellation.Token);

        Assert.Equal(new MembershipRoleChangeResult(MembershipRoleChangeStatus.Updated, 4), result);
        Assert.Equal(("issuer", "subject", fake.OrganizationId), fake.ActorRequest);
        Assert.Equal(RoleChangeCalls, fake.Calls);
        Assert.Equal((fake.State!.Membership, fake.ActorId, RoleCodes.Admin, 3L, "test", cancellation.Token), fake.RoleChange);
    }

    /// <summary>Checks version overflow prevents role mutation and disposes the transaction.</summary>
    /// <returns>A task representing the asynchronous operation.</returns>
    [Fact]
    public async Task RoleVersionOverflowDoesNotMutate()
    {
        var fake = new MembershipMutationFake();
        fake.State = fake.State! with { Version = long.MaxValue };

        await Assert.ThrowsAsync<OverflowException>(() => new ChangeMembershipRoleService(fake).ChangeAsync(new("issuer", "subject", fake.OrganizationId,
            fake.MemberId, RoleCodes.Admin, long.MaxValue, "test")));

        Assert.Equal(RoleChangeWithoutMutationCalls, fake.Calls);
        Assert.Null(fake.RoleChange);
    }

    /// <summary>Checks persistence failure propagates and disposes the transaction.</summary>
    /// <returns>A task representing the asynchronous operation.</returns>
    [Fact]
    public async Task MutationFailureIsSurfacedAndTransactionIsDisposed()
    {
        var fake = new MembershipMutationFake { MutationError = new InvalidOperationException("audit failed") };

        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => new RemoveMembershipService(fake).RemoveAsync(new("issuer", "subject",
            fake.OrganizationId, fake.MemberId, 3, "test")));

        Assert.Equal("audit failed", error.Message);
        Assert.Equal(RemovalCalls, fake.Calls);
    }
}

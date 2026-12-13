using Identity.Domain;
using Identity.Domain.Memberships;
using Identity.Domain.Organizations;
using Xunit;

namespace Identity.UnitTests.Features.Organizations;

/// <summary>Verifies domain decisions and invariants for ownership transfer.</summary>
public sealed class OrganizationTests
{
    private readonly Guid organizationId = Guid.NewGuid();
    private readonly Guid ownerId = Guid.NewGuid();
    private readonly Guid targetId = Guid.NewGuid();

    /// <summary>Checks transfer decisions for active and inactive organizations, owners, and targets.</summary>
    [Fact]
    public void TransferRequiresActiveOrganizationOwnerAndTarget()
    {
        var owner = Member(ownerId, RoleCodes.Owner);
        var target = Member(targetId, RoleCodes.Admin);

        Assert.Equal(OwnershipTransferDecision.Allowed, Evaluate(true, owner, targetId, target, true));
        Assert.Equal(OwnershipTransferDecision.OrganizationInactive, Evaluate(false, owner, targetId, target, true));
        Assert.Equal(OwnershipTransferDecision.CurrentOwnerInactive, Evaluate(true, Member(ownerId, RoleCodes.Owner, false), targetId, target, true));
        Assert.Equal(OwnershipTransferDecision.AlreadyOwner, Evaluate(true, owner, ownerId, owner, true));
        Assert.Equal(OwnershipTransferDecision.TargetNotActive, Evaluate(true, owner, targetId, null, true));
        Assert.Equal(OwnershipTransferDecision.TargetNotActive, Evaluate(true, owner, targetId, Member(targetId, RoleCodes.Admin, false), true));
        Assert.Equal(OwnershipTransferDecision.TargetNotActive, Evaluate(true, owner, targetId, target, false));
    }

    /// <summary>Checks invalid membership combinations, identifiers, and missing transfer reasons are rejected.</summary>
    [Fact]
    public void TransferRejectsInconsistentMembershipStateAndMissingReason()
    {
        var owner = Member(ownerId, RoleCodes.Owner);
        var target = Member(targetId, RoleCodes.Admin);
        var organization = new Organization(organizationId, ownerId, true);

        Assert.Throws<ArgumentException>(() => Evaluate(true, Member(ownerId, RoleCodes.Admin), targetId, target, true));
        Assert.Throws<ArgumentException>(() => Evaluate(true, owner, targetId, new Membership(Guid.NewGuid(), Guid.NewGuid(), targetId, RoleCodes.Admin, true), true));
        Assert.Throws<ArgumentException>(() => Evaluate(true, owner, targetId, Member(targetId, RoleCodes.Owner), true));
        Assert.Throws<ArgumentException>(() => Evaluate(true, owner, targetId, Member(targetId, "Unknown"), true));
        Assert.Throws<ArgumentException>(() => Evaluate(true, owner, ownerId, Member(ownerId, RoleCodes.Owner, false), true));
        Assert.Throws<ArgumentException>(() => organization.EvaluateOwnershipTransfer(owner, targetId, target, true, " "));
        Assert.Throws<ArgumentException>(() => organization.EvaluateOwnershipTransfer(owner, Guid.Empty, target, true, "approved"));
        Assert.Throws<ArgumentException>(() => new Organization(Guid.Empty, ownerId, true));
        Assert.Throws<ArgumentException>(() => new Organization(organizationId, Guid.Empty, true));
    }

    private Membership Member(Guid userId, string role, bool active = true) => new(Guid.NewGuid(), organizationId, userId, role, active);

    private OwnershipTransferDecision Evaluate(bool active, Membership owner, Guid targetUserId, Membership? target, bool targetActive) =>
        new Organization(organizationId, ownerId, active).EvaluateOwnershipTransfer(owner, targetUserId, target, targetActive, "approved transfer");
}

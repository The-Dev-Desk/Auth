using Identity.Domain;
using Identity.Domain.Memberships;
using Xunit;

namespace Identity.UnitTests.Features.Memberships;

/// <summary>Verifies membership domain invariants and decisions.</summary>
public sealed class MembershipTests
{
    /// <summary>Checks removal protects the designated owner.</summary>
    [Fact]
    public void RemovalRequiresNonOwner()
    {
        var ownerId = Guid.NewGuid();
        var member = new Membership(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), RoleCodes.Member, true);

        Assert.Equal(MembershipRemovalDecision.OwnerRemovalProhibited, member.EvaluateRemoval(member.UserId));
        Assert.Equal(MembershipRemovalDecision.Allowed, member.EvaluateRemoval(ownerId));
        Assert.Throws<ArgumentException>(() => member.EvaluateRemoval(Guid.Empty));
    }

    /// <summary>Checks ordinary role changes protect owner roles and memberships.</summary>
    [Fact]
    public void OrdinaryRoleChangesProtectOwnershipBeforeCheckingDelegation()
    {
        var organizationId = Guid.NewGuid();
        var owner = new Membership(Guid.NewGuid(), organizationId, Guid.NewGuid(), RoleCodes.Owner, true);
        var member = new Membership(Guid.NewGuid(), organizationId, Guid.NewGuid(), RoleCodes.Member, true);

        Assert.Equal(MembershipRoleChangeDecision.OwnerRoleReserved, owner.EvaluateRoleChange(RoleCodes.Owner));
        Assert.Equal(MembershipRoleChangeDecision.OwnerRoleReserved, member.EvaluateRoleChange(RoleCodes.Owner));
        Assert.Equal(MembershipRoleChangeDecision.OwnerMembershipProtected, owner.EvaluateRoleChange(RoleCodes.Admin));
        Assert.Equal(MembershipRoleChangeDecision.Eligible, member.EvaluateRoleChange(RoleCodes.Admin));
        Assert.Throws<ArgumentException>(() => member.EvaluateRoleChange("Unknown"));
        Assert.Throws<ArgumentException>(() => member.EvaluateRoleChange(" "));
    }

    /// <summary>Checks membership construction requires valid identifiers and a role.</summary>
    [Fact]
    public void MembershipRequiresIdentityAndOrganization()
    {
        var id = Guid.NewGuid();
        Assert.Throws<ArgumentException>(() => new Membership(Guid.Empty, id, id, RoleCodes.Member, true));
        Assert.Throws<ArgumentException>(() => new Membership(id, Guid.Empty, id, RoleCodes.Member, true));
        Assert.Throws<ArgumentException>(() => new Membership(id, id, Guid.Empty, RoleCodes.Member, true));
        Assert.Throws<ArgumentNullException>(() => new Membership(id, id, id, null!, true));
    }
}

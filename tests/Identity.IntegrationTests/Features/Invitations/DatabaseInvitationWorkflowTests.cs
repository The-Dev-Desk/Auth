using Identity.Application.Features.Invitations;
using Identity.Application.Features.Invitations.Accept;
using Identity.Application.Features.Invitations.Create;
using Identity.Application.Features.Invitations.Revoke;
using Identity.Application.Features.Invitations.Secrets;
using Identity.Application.Features.Memberships.Remove;
using Identity.Application.Features.Onboarding;
using Identity.Application.Identity;
using Identity.Domain;
using Identity.Infrastructure.Persistence.Database;
using Identity.Infrastructure.Persistence.Entities;
using Identity.Infrastructure.Persistence.Invitations;
using Identity.Infrastructure.Persistence.Invitations.Accept;
using Identity.Infrastructure.Persistence.Invitations.Create;
using Identity.Infrastructure.Persistence.Invitations.Revoke;
using Identity.Infrastructure.Persistence.Memberships;
using Identity.Infrastructure.Persistence.Onboarding;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace Identity.IntegrationTests.Features.Invitations;

/// <summary>Verifies invitation workflows against the database.</summary>
/// <param name="fixture">The shared database fixture.</param>
[Collection(DatabaseCollection.Name)]
public sealed class DatabaseInvitationWorkflowTests(DatabaseFixture fixture)
{
    /// <summary>Checks creation, acceptance, and revocation outcomes, replay behavior, and persisted effects.</summary>
    [Fact]
    public async Task CreationAcceptanceAndRevocationAreAtomicAndIdempotent()
    {
        var owner = new IdentityProfile("https://issuer.example.invalid/", Guid.NewGuid().ToString(), "owner@example.invalid", true, "Owner");
        var invited = owner with { Subject = Guid.NewGuid().ToString(), Email = "invited@example.invalid", DisplayName = "Invited" };
        await using var db = fixture.CreateContext();
        var organization = await new OnboardingStore(db, TimeProvider.System).CreateAsync(owner, "Organization", "onboarding", "test", CancellationToken.None);
        db.ChangeTracker.Clear();
        var protector = new TestProtector();
        var create = new CreateInvitationService(new InvitationCreationStore(db, protector, TimeProvider.System), TimeProvider.System);
        var expiration = DateTimeOffset.UtcNow.AddDays(1);
        async Task<InvitationCreationResult> Create(string email, string key) => await create.CreateAsync(
            new(owner.Issuer, owner.Subject, organization.OrganizationId, email, RoleCodes.User, expiration, key, "test"), CancellationToken.None);
        var first = await Create(invited.Email, "request");
        Assert.Equal(InvitationCreationStatus.Created, first.Status);
        var token = protector.Tokens[first.Invitation!.Id];
        Assert.Equal(InvitationCreationStatus.Replayed, (await Create(invited.Email, "request")).Status);
        Assert.Equal(InvitationCreationStatus.IdempotencyConflict, (await Create("other@example.invalid", "request")).Status);
        Assert.Equal(InvitationCreationStatus.AlreadyPending, (await Create(invited.Email, "another")).Status);
        db.ChangeTracker.Clear();
        async Task<InvitationAcceptanceResult> Accept(IdentityProfile profile) => await new AcceptInvitationService(
            new TestIdentityProvider(profile), new InvitationAcceptanceStore(db, TimeProvider.System), TimeProvider.System)
            .AcceptAsync(profile.Issuer, profile.Subject, InvitationToken.Encode(first.Invitation.Id, token), "test", false, CancellationToken.None);
        Assert.Equal(InvitationAcceptanceStatus.InvalidOrExpired, (await Accept(invited with { Email = "wrong@example.invalid" })).Status);
        var accepted = await Accept(invited);
        Assert.Equal(InvitationAcceptanceStatus.Accepted, accepted.Status);
        Assert.Equal(organization.OrganizationId, accepted.OrganizationId);
        db.ChangeTracker.Clear();
        Assert.Equal(InvitationAcceptanceStatus.Replayed, (await Accept(invited)).Status);
        Assert.False(await db.Set<OutboxSecret>().AnyAsync(x => x.InvitationId == first.Invitation.Id));
        Assert.Equal(1, await db.Set<AuditRecord>().CountAsync(x => x.OrganizationId == organization.OrganizationId && x.Action == "invitation.accepted"));

        var membership = await db.Set<Membership>().AsNoTracking()
            .SingleAsync(x => x.OrganizationId == organization.OrganizationId && x.UserId == accepted.UserId);
        var remove = new RemoveMembershipService(new MembershipMutationStore(db, TimeProvider.System));
        Assert.Equal(MembershipRemovalStatus.Removed, await remove.RemoveAsync(new(owner.Issuer, owner.Subject,
            organization.OrganizationId, membership.Id, membership.Version, "test")));
        db.ChangeTracker.Clear();
        var reinvitation = await Create(invited.Email, "reinvite");
        Assert.Equal(InvitationCreationStatus.Created, reinvitation.Status);
        db.ChangeTracker.Clear();
        var reaccepted = await new AcceptInvitationService(new TestIdentityProvider(invited),
            new InvitationAcceptanceStore(db, TimeProvider.System), TimeProvider.System)
            .AcceptAsync(invited.Issuer, invited.Subject, InvitationToken.Encode(reinvitation.Invitation!.Id,
                protector.Tokens[reinvitation.Invitation.Id]), "test", false, CancellationToken.None);
        Assert.Equal(InvitationAcceptanceStatus.Accepted, reaccepted.Status);
        Assert.Equal(accepted.UserId, reaccepted.UserId);
        Assert.Equal(1, await db.Set<Membership>().CountAsync(x => x.OrganizationId == organization.OrganizationId && x.UserId == accepted.UserId));

        db.ChangeTracker.Clear();
        var second = await Create("revoked@example.invalid", "revoke");
        Assert.Equal(InvitationCreationStatus.Created, second.Status);
        db.ChangeTracker.Clear();
        var revoke = new RevokeInvitationService(new InvitationRevocationStore(db), TimeProvider.System);
        Assert.Equal(InvitationRevocationStatus.PreconditionFailed, (await revoke.RevokeAsync(owner.Issuer, owner.Subject, organization.OrganizationId, second.Invitation!.Id, 1, "test", CancellationToken.None)).Status);
        Assert.Equal(InvitationRevocationStatus.Revoked, (await revoke.RevokeAsync(owner.Issuer, owner.Subject, organization.OrganizationId, second.Invitation.Id, 0, "test", CancellationToken.None)).Status);
        db.ChangeTracker.Clear();
        Assert.Equal(InvitationRevocationStatus.AlreadyRevoked, (await revoke.RevokeAsync(owner.Issuer, owner.Subject, organization.OrganizationId, second.Invitation.Id, 1, "test", CancellationToken.None)).Status);
        Assert.False(await db.Set<OutboxSecret>().AnyAsync(x => x.InvitationId == second.Invitation.Id));
    }

    private sealed class TestIdentityProvider(IdentityProfile profile) : IIdentityProvider
    {
        /// <inheritdoc />
        public Task<IdentityProfile> GetProfileAsync(string issuer, string subject, CancellationToken cancellationToken) => Task.FromResult(profile);
    }

    private sealed class TestProtector : IInvitationSecretProtector
    {
        /// <summary>Gets the tokens recorded by invitation identifier.</summary>
        public Dictionary<Guid, byte[]> Tokens { get; } = [];
        /// <inheritdoc />
        public Task<ProtectedInvitationSecret> ProtectAsync(Guid organizationId, Guid invitationId, Guid messageId, ReadOnlyMemory<byte> token, CancellationToken cancellationToken)
        {
            Tokens[invitationId] = token.ToArray();
            return Task.FromResult(new ProtectedInvitationSecret("test", new byte[12], new byte[32], new byte[16]));
        }

        /// <inheritdoc />
        public Task<byte[]> UnprotectAsync(Guid organizationId, Guid invitationId, Guid messageId, ProtectedInvitationSecret secret, CancellationToken cancellationToken)
            => Task.FromResult(Tokens[invitationId]);
    }
}

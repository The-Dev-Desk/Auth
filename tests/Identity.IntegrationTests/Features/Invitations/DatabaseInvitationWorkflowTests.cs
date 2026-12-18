using Identity.Application.Features.Invitations;
using Identity.Application.Features.Invitations.Accept;
using Identity.Application.Features.Invitations.Create;
using Identity.Application.Features.Invitations.Resend;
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
using Identity.Infrastructure.Persistence.Invitations.Resend;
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
    /// <summary>Verifies resend rotates credentials, fences stale requests, and preserves idempotent replay.</summary>
    /// <returns>A task representing the asynchronous operation.</returns>
    [Fact]
    public async Task ResendRotatesTokenAndEnforcesReplayAndCooldown()
    {
        var owner = new IdentityProfile("https://issuer.example.invalid/", Guid.NewGuid().ToString(), $"{Guid.NewGuid():N}@example.invalid", true, "Owner");
        var recipient = owner with { Subject = Guid.NewGuid().ToString(), Email = "resend-recipient@example.invalid" };
        await using var db = fixture.CreateContext();
        var organization = await new OnboardingStore(db, TimeProvider.System).CreateAsync(owner, "Resend", "resend-onboarding", "test", CancellationToken.None);
        db.ChangeTracker.Clear();
        var protector = new TestProtector();
        var created = await new CreateInvitationService(new InvitationCreationStore(db, protector, TimeProvider.System), TimeProvider.System)
            .CreateAsync(new(owner.Issuer, owner.Subject, organization.OrganizationId, recipient.Email, RoleCodes.Member,
                DateTimeOffset.UtcNow.AddDays(1), "initial", "test"));
        var invitation = created.Invitation!;
        var oldToken = protector.Tokens[invitation.Id].ToArray();
        db.ChangeTracker.Clear();
        var service = new ResendInvitationService(new InvitationResendStore(db, protector), TimeProvider.System);
        var input = new InvitationResendInput(owner.Issuer, owner.Subject, organization.OrganizationId, invitation.Id, 0, "resend", "test");
        var resent = await service.ResendAsync(input);
        Assert.Equal(InvitationResendStatus.Queued, resent.Status);
        Assert.Equal(1, resent.Invitation!.Version);
        Assert.True(resent.Invitation.ExpiresAt > invitation.ExpiresAt);
        var newToken = protector.Tokens[invitation.Id].ToArray();
        Assert.NotEqual(oldToken, newToken);
        Assert.Single(await db.OutboxSecrets.AsNoTracking().Where(x => x.InvitationId == invitation.Id).ToListAsync());
        var replay = await service.ResendAsync(input);
        Assert.Equal(InvitationResendStatus.Replayed, replay.Status);
        Assert.Equal(resent.Invitation, replay.Invitation);
        Assert.Equal(InvitationResendStatus.IdempotencyConflict,
            (await service.ResendAsync(input with { ExpectedVersion = 1 })).Status);
        Assert.Equal(InvitationResendStatus.PreconditionFailed,
            (await service.ResendAsync(input with { IdempotencyKey = "stale" })).Status);
        Assert.Equal(InvitationResendStatus.RateLimited,
            (await service.ResendAsync(input with { ExpectedVersion = 1, IdempotencyKey = "too-soon" })).Status);
        var accept = new AcceptInvitationService(new TestIdentityProvider(recipient), new InvitationAcceptanceStore(db, TimeProvider.System), TimeProvider.System);
        Assert.Equal(InvitationAcceptanceStatus.InvalidOrExpired,
            (await accept.AcceptAsync(recipient.Issuer, recipient.Subject, InvitationToken.Encode(invitation.Id, oldToken), "test", false)).Status);
        db.ChangeTracker.Clear();
        Assert.Equal(InvitationAcceptanceStatus.Accepted,
            (await accept.AcceptAsync(recipient.Issuer, recipient.Subject, InvitationToken.Encode(invitation.Id, newToken), "test", false)).Status);
        db.ChangeTracker.Clear();
        Assert.Equal(InvitationResendStatus.PreconditionFailed,
            (await service.ResendAsync(input with { ExpectedVersion = 1, IdempotencyKey = "accepted" })).Status);
        Assert.Equal(InvitationResendStatus.NotPending,
            (await service.ResendAsync(input with { ExpectedVersion = 2, IdempotencyKey = "accepted-current" })).Status);
    }

    /// <summary>Checks creation, acceptance, and revocation outcomes, replay behavior, and persisted effects.</summary>
    /// <returns>A task representing the asynchronous operation.</returns>
    [Fact]
    public async Task CreationAcceptanceAndRevocationAreAtomicAndIdempotent()
    {
        var owner = new IdentityProfile("https://issuer.example.invalid/", Guid.NewGuid().ToString(), $"{Guid.NewGuid():N}@example.invalid", true, "Owner");
        var invited = owner with { Subject = Guid.NewGuid().ToString(), Email = "invited@example.invalid", DisplayName = "Invited" };
        await using var db = fixture.CreateContext();
        var organization = await new OnboardingStore(db, TimeProvider.System).CreateAsync(owner, "Organization", "onboarding", "test", CancellationToken.None);
        db.ChangeTracker.Clear();
        var protector = new TestProtector();
        var create = new CreateInvitationService(new InvitationCreationStore(db, protector, TimeProvider.System), TimeProvider.System);
        var expiration = DateTimeOffset.UtcNow.AddDays(1);
        async Task<InvitationCreationResult> Create(string email, string key) => await create.CreateAsync(
            new(owner.Issuer, owner.Subject, organization.OrganizationId, email, RoleCodes.Member, expiration, key, "test"), CancellationToken.None);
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
        Assert.Equal(InvitationCreationStatus.AlreadyMember, (await Create(invited.Email, "already-member")).Status);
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

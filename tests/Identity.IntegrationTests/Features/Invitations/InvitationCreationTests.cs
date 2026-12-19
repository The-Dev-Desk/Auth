using System.Security.Cryptography;
using Identity.Application.Features.Invitations;
using Identity.Application.Features.Invitations.Accept;
using Identity.Application.Features.Invitations.Create;
using Identity.Application.Features.Invitations.Revoke;
using Identity.Application.Features.Invitations.Secrets;
using Identity.Application.Features.Onboarding;
using Identity.Application.Identity;
using Identity.Domain;
using Identity.Infrastructure.Persistence.Database;
using Identity.Infrastructure.Persistence.Entities;
using Identity.Infrastructure.Persistence.Invitations;
using Identity.Infrastructure.Persistence.Invitations.Accept;
using Identity.Infrastructure.Persistence.Invitations.Create;
using Identity.Infrastructure.Persistence.Invitations.Revoke;
using Identity.Infrastructure.Persistence.Onboarding;
using Identity.Infrastructure.Security;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace Identity.IntegrationTests.Features.Invitations;

/// <summary>Verifies database-backed invitation creation, acceptance, and revocation.</summary>
/// <param name="fixture">The database fixture used for each scenario.</param>
public sealed class InvitationCreationTests(DatabaseFixture fixture) : IClassFixture<DatabaseFixture>
{
    /// <summary>Checks stored token protection, replay, conflicts, and duplicate pending invitations.</summary>
    /// <returns>A task representing the asynchronous operation.</returns>
    [Fact]
    public async Task CreationStoresOnlyHashAndEncryptedDeliveryMaterialAndReplaysSafely()
    {
        var profile = Profile();
        var owner = await CreateUser(profile);
        var keys = new TestKeyProvider();
        var expires = DateTimeOffset.UtcNow.AddDays(1);
        var first = await Create(profile, owner.OrganizationId, "person@example.invalid", RoleCodes.Member, expires, "invitation-1", keys);
        var replay = await Create(profile, owner.OrganizationId, "person@example.invalid", RoleCodes.Member, expires, "invitation-1", keys);
        var conflict = await Create(profile, owner.OrganizationId, "other@example.invalid", RoleCodes.Member, expires, "invitation-1", keys);
        var duplicate = await Create(profile, owner.OrganizationId, "PERSON@example.invalid", RoleCodes.Member, expires, "invitation-2", keys);
        Assert.Equal(InvitationCreationStatus.Created, first.Status);
        Assert.Equal(InvitationCreationStatus.Replayed, replay.Status);
        Assert.Equal(first.Invitation, replay.Invitation);
        Assert.Equal(InvitationCreationStatus.IdempotencyConflict, conflict.Status);
        Assert.Equal(InvitationCreationStatus.AlreadyPending, duplicate.Status);

        await using var db = CreateContext();
        var invitation = await db.Invitations.SingleAsync(x => x.Id == first.Invitation!.Id);
        var secret = await db.OutboxSecrets.SingleAsync(x => x.InvitationId == invitation.Id);
        Assert.Equal(secret.MessageId, (await db.OutboxSecrets.SingleAsync(x => x.OrganizationId == owner.OrganizationId)).MessageId);
        var decrypted = await new InvitationSecretProtector(keys).UnprotectAsync(owner.OrganizationId, invitation.Id, secret.MessageId,
            new ProtectedInvitationSecret(secret.KeyVersion, secret.Nonce, secret.Ciphertext, secret.Tag), CancellationToken.None);
        try
        {
            Assert.Equal(invitation.TokenHash, SHA256.HashData(decrypted));
            Assert.Equal(1, await db.AuditRecords.CountAsync(x => x.OrganizationId == owner.OrganizationId && x.Action == "invitation.created"));
            Assert.False(await db.IdempotencyRecords.AnyAsync(x => x.Key == "invitation-2"));
        }
        finally { CryptographicOperations.ZeroMemory(decrypted); }
    }

    /// <summary>Checks replay and conflicting requests do not need a key, while new requests do.</summary>
    /// <returns>A task representing the asynchronous operation.</returns>
    [Fact]
    public async Task AuthorizedReplayDoesNotRequireTheEncryptionKey()
    {
        var profile = Profile();
        var owner = await CreateUser(profile);
        var keys = new TestKeyProvider();
        var expires = DateTimeOffset.UtcNow.AddDays(1);
        var created = await Create(profile, owner.OrganizationId, "replay@example.invalid", RoleCodes.Member, expires, "key-replay", keys);
        keys.Fail = true;

        var replay = await Create(profile, owner.OrganizationId, "replay@example.invalid", RoleCodes.Member, expires, "key-replay", keys);
        Assert.Equal(InvitationCreationStatus.Replayed, replay.Status);
        Assert.Equal(created.Invitation, replay.Invitation);
        await Assert.ThrowsAsync<InvitationEncryptionKeyUnavailableException>(() => Create(profile, owner.OrganizationId,
            "new@example.invalid", RoleCodes.Member, expires, "new-key", keys));
        var conflict = await Create(profile, owner.OrganizationId, "changed@example.invalid", RoleCodes.Member, expires, "key-replay", keys);
        Assert.Equal(InvitationCreationStatus.IdempotencyConflict, conflict.Status);

        await using var db = CreateContext();
        Assert.Equal(1, await db.Invitations.CountAsync(x => x.OrganizationId == owner.OrganizationId));
        Assert.Equal(1, await db.OutboxSecrets.CountAsync(x => x.OrganizationId == owner.OrganizationId));
        Assert.Equal(1, await db.AuditRecords.CountAsync(x => x.OrganizationId == owner.OrganizationId && x.Action == "invitation.created"));
    }

    /// <summary>Checks concurrent identical creation yields one invitation and one replay.</summary>
    /// <returns>A task representing the asynchronous operation.</returns>
    [Fact]
    public async Task ConcurrentCreationRechecksReplayAfterProtectingTheSecret()
    {
        var profile = Profile();
        var owner = await CreateUser(profile);
        var keys = new TestKeyProvider { Synchronize = true };
        var expires = DateTimeOffset.UtcNow.AddDays(1);
        var results = await Task.WhenAll(
            Create(profile, owner.OrganizationId, "concurrent@example.invalid", RoleCodes.Member, expires, "concurrent-key", keys),
            Create(profile, owner.OrganizationId, "concurrent@example.invalid", RoleCodes.Member, expires, "concurrent-key", keys));
        Assert.Single(results, result => result.Status == InvitationCreationStatus.Created);
        Assert.Single(results, result => result.Status == InvitationCreationStatus.Replayed);
        Assert.Equal(results[0].Invitation, results[1].Invitation);
        await using var db = CreateContext();
        Assert.Equal(1, await db.Invitations.CountAsync(x => x.OrganizationId == owner.OrganizationId));
        Assert.Equal(1, await db.OutboxSecrets.CountAsync(x => x.OrganizationId == owner.OrganizationId));
    }

    /// <summary>Checks permission changes during key retrieval are observed without holding database locks.</summary>
    /// <returns>A task representing the asynchronous operation.</returns>
    [Fact]
    public async Task CreationRechecksPermissionsAfterKeyRetrievalWithoutHoldingDatabaseLocks()
    {
        var profile = Profile();
        var owner = await CreateUser(profile);
        var keys = new TestKeyProvider { Hold = true };
        await using var db = CreateContext();
        var ownerRole = await db.Roles.Where(x => x.Code == RoleCodes.Owner).Select(x => x.Id).SingleAsync();
        var invitationWrite = await db.Permissions.Where(x => x.Code == PermissionCodes.Tenant.InvitationWrite).Select(x => x.Id).SingleAsync();
        await db.Database.ExecuteSqlRawAsync("DISABLE TRIGGER dbo.TR_RolePermissions_Protect ON dbo.RolePermissions");
        Task<InvitationCreationResult>? operation = null;
        try
        {
            operation = Create(profile, owner.OrganizationId, "recheck@example.invalid", RoleCodes.Member,
                DateTimeOffset.UtcNow.AddDays(1), "recheck", keys);
            await keys.Requested.Task.WaitAsync(TimeSpan.FromSeconds(15));
            Assert.Equal(1, await db.RolePermissions.Where(x => x.RoleId == ownerRole && x.PermissionId == invitationWrite)
                .ExecuteDeleteAsync().WaitAsync(TimeSpan.FromSeconds(15)));
            keys.Release.TrySetResult();
            Assert.Equal(InvitationCreationStatus.Forbidden, (await operation).Status);
            Assert.False(await db.Invitations.AnyAsync(x => x.OrganizationId == owner.OrganizationId));
            Assert.False(await db.OutboxSecrets.AnyAsync(x => x.OrganizationId == owner.OrganizationId));
        }
        finally
        {
            keys.Release.TrySetResult();
            try
            {
                if (operation is not null && !operation.IsCompleted) await operation;
            }
            finally
            {
                try
                {
                    if (!await db.RolePermissions.AnyAsync(x => x.RoleId == ownerRole && x.PermissionId == invitationWrite))
                    {
                        db.RolePermissions.Add(new RolePermission { RoleId = ownerRole, PermissionId = invitationWrite });
                        await db.SaveChangesAsync();
                    }
                }
                finally { await db.Database.ExecuteSqlRawAsync("ENABLE TRIGGER dbo.TR_RolePermissions_Protect ON dbo.RolePermissions"); }
            }
        }
    }

    /// <summary>Checks failed creation auditing rolls back the invitation, delivery secret, and idempotency record.</summary>
    /// <returns>A task representing the asynchronous operation.</returns>
    [Fact]
    public async Task CreationRollsBackInvitationAndDeliveryWhenAuditFails()
    {
        var profile = Profile();
        var owner = await CreateUser(profile);
        await using var connection = new SqlConnection(fixture.ConnectionString);
        await connection.OpenAsync();
        await using (var setup = new SqlCommand("ALTER TABLE AuditRecords WITH NOCHECK ADD CONSTRAINT test_reject_invitation_create CHECK (Action <> 'invitation.created')", connection))
            await setup.ExecuteNonQueryAsync();
        try
        {
            await Assert.ThrowsAsync<DbUpdateException>(() => Create(profile, owner.OrganizationId, "rollback@example.invalid", RoleCodes.Member,
                DateTimeOffset.UtcNow.AddDays(1), "creation-rollback", new TestKeyProvider()));
            await using var db = CreateContext();
            Assert.False(await db.Invitations.AnyAsync(x => x.OrganizationId == owner.OrganizationId));
            Assert.False(await db.OutboxSecrets.AnyAsync(x => x.OrganizationId == owner.OrganizationId));
            Assert.False(await db.IdempotencyRecords.AnyAsync(x => x.Key == "creation-rollback"));
            Assert.False(await db.AuditRecords.AnyAsync(x => x.OrganizationId == owner.OrganizationId && x.Action == "invitation.created"));
        }
        finally
        {
            await using var cleanup = new SqlCommand("ALTER TABLE AuditRecords DROP CONSTRAINT test_reject_invitation_create", connection);
            await cleanup.ExecuteNonQueryAsync();
        }
    }

    /// <summary>Checks the database rejects moving an invitation delivery secret to another tenant.</summary>
    /// <returns>A task representing the asynchronous operation.</returns>
    [Fact]
    public async Task DeliverySecretCannotBeMovedAcrossTenants()
    {
        var profile = Profile();
        var owner = await CreateUser(profile);
        var other = await CreateUser(Profile());
        var created = await Create(profile, owner.OrganizationId, "tenant-isolation@example.invalid", RoleCodes.Member,
            DateTimeOffset.UtcNow.AddDays(1), "tenant-isolation", new TestKeyProvider());
        await using var db = CreateContext();
        var invitationId = created.Invitation!.Id;
        var messageId = await db.OutboxSecrets.Where(x => x.InvitationId == invitationId).Select(x => x.MessageId).SingleAsync();
        var error = await Assert.ThrowsAsync<SqlException>(() => db.OutboxSecrets.Where(x => x.MessageId == messageId)
            .ExecuteUpdateAsync(set => set.SetProperty(x => x.OrganizationId, other.OrganizationId)));
        Assert.Equal(547, error.Number);
        Assert.True(await db.OutboxSecrets.AnyAsync(x => x.MessageId == messageId && x.OrganizationId == owner.OrganizationId));
    }

    /// <summary>Checks expired invitation replacement is audited and rolls back if expiration auditing fails.</summary>
    /// <returns>A task representing the asynchronous operation.</returns>
    [Fact]
    public async Task ReplacingExpiredInvitationAuditsExpirationAndRollsBackWhenAuditFails()
    {
        var profile = Profile();
        var owner = await CreateUser(profile);
        var keys = new TestKeyProvider();
        var expires = DateTimeOffset.UtcNow.AddDays(1);
        var first = await Create(profile, owner.OrganizationId, "replace@example.invalid", RoleCodes.Member, expires, "replace-first", keys);
        var firstId = first.Invitation!.Id;
        await using var db = CreateContext();
        var originalMessageId = await db.OutboxSecrets.Where(x => x.InvitationId == firstId).Select(x => x.MessageId).SingleAsync();
        await db.Invitations.Where(x => x.Id == firstId).ExecuteUpdateAsync(set => set.SetProperty(x => x.ExpiresAt, DateTimeOffset.UtcNow.AddMinutes(-1)));

        await using var connection = new SqlConnection(fixture.ConnectionString);
        await connection.OpenAsync();
        await using (var setup = new SqlCommand("ALTER TABLE AuditRecords WITH NOCHECK ADD CONSTRAINT test_reject_replacement_expiry CHECK (Action <> 'invitation.expired')", connection))
            await setup.ExecuteNonQueryAsync();
        try
        {
            await Assert.ThrowsAsync<DbUpdateException>(() => Create(profile, owner.OrganizationId, "REPLACE@example.invalid", RoleCodes.Member, expires, "replace-second", keys));
            var unchanged = await db.Invitations.AsNoTracking().SingleAsync(x => x.Id == firstId);
            Assert.Equal("pending", unchanged.Status);
            Assert.Equal(0, unchanged.Version);
            Assert.True(await db.OutboxSecrets.AnyAsync(x => x.MessageId == originalMessageId && x.InvitationId == firstId));
            Assert.Equal(1, await db.Invitations.CountAsync(x => x.OrganizationId == owner.OrganizationId));
            Assert.False(await db.IdempotencyRecords.AnyAsync(x => x.Key == "replace-second"));
            Assert.False(await db.AuditRecords.AnyAsync(x => x.OrganizationId == owner.OrganizationId && x.Action == "invitation.expired"));
        }
        finally
        {
            await using var cleanup = new SqlCommand("ALTER TABLE AuditRecords DROP CONSTRAINT test_reject_replacement_expiry", connection);
            await cleanup.ExecuteNonQueryAsync();
        }

        var replacement = await Create(profile, owner.OrganizationId, "REPLACE@example.invalid", RoleCodes.Member, expires, "replace-second", keys);
        Assert.Equal(InvitationCreationStatus.Created, replacement.Status);
        var replay = await Create(profile, owner.OrganizationId, "REPLACE@example.invalid", RoleCodes.Member, expires, "replace-second", keys);
        Assert.Equal(InvitationCreationStatus.Replayed, replay.Status);
        Assert.Equal(replacement.Invitation, replay.Invitation);
        var expired = await db.Invitations.AsNoTracking().SingleAsync(x => x.Id == firstId);
        Assert.Equal("expired", expired.Status);
        Assert.Equal(1, expired.Version);
        Assert.False(await db.OutboxSecrets.AnyAsync(x => x.InvitationId == firstId));
        var replacementId = replacement.Invitation!.Id;
        Assert.NotEqual(firstId, replacementId);
        var newInvitation = await db.Invitations.AsNoTracking().SingleAsync(x => x.Id == replacementId);
        Assert.Equal("pending", newInvitation.Status);
        Assert.Equal(0, newInvitation.Version);
        var newMessageId = await db.OutboxSecrets.Where(x => x.InvitationId == replacementId).Select(x => x.MessageId).SingleAsync();
        Assert.NotEqual(originalMessageId, newMessageId);
        var audit = await db.AuditRecords.SingleAsync(x => x.OrganizationId == owner.OrganizationId && x.Action == "invitation.expired");
        Assert.Equal("system", audit.ActorType);
        Assert.Equal("invitation-creation", audit.ActorId);
        Assert.Equal("invitation", audit.TargetType);
        Assert.Equal(firstId.ToString(), audit.TargetId);
        Assert.Equal("test", audit.CorrelationId);
        Assert.Equal(2, await db.AuditRecords.CountAsync(x => x.OrganizationId == owner.OrganizationId && x.Action == "invitation.created"));
    }

    /// <summary>Checks invitation creation rejects cross-tenant access and privilege escalation.</summary>
    /// <returns>A task representing the asynchronous operation.</returns>
    [Fact]
    public async Task CreationRejectsCrossTenantAndPrivilegesTheActorDoesNotPossess()
    {
        var profile = Profile();
        var outsider = Profile();
        var owner = await CreateUser(profile);
        await CreateUser(outsider);
        var keys = new TestKeyProvider();
        var expires = DateTimeOffset.UtcNow.AddDays(1);
        Assert.Equal(InvitationCreationStatus.Inaccessible,
            (await Create(outsider, owner.OrganizationId, "person@example.invalid", RoleCodes.Member, expires, "outside", keys)).Status);
        await using var db = CreateContext();
        var ownerRole = await db.Roles.Where(x => x.Code == RoleCodes.Owner).Select(x => x.Id).SingleAsync();
        var organizationRead = await db.Permissions.Where(x => x.Code == PermissionCodes.Tenant.OrganizationRead).Select(x => x.Id).SingleAsync();
        await db.Database.ExecuteSqlRawAsync("DISABLE TRIGGER dbo.TR_RolePermissions_Protect ON dbo.RolePermissions");
        try
        {
            await db.RolePermissions.Where(x => x.RoleId == ownerRole && x.PermissionId == organizationRead).ExecuteDeleteAsync();
            Assert.Equal(InvitationCreationStatus.Forbidden,
                (await Create(profile, owner.OrganizationId, "person@example.invalid", RoleCodes.Member, expires, "escalation", keys)).Status);
            Assert.False(await db.Invitations.AnyAsync(x => x.OrganizationId == owner.OrganizationId));
        }
        finally
        {
            try
            {
                db.RolePermissions.Add(new RolePermission { RoleId = ownerRole, PermissionId = organizationRead });
                await db.SaveChangesAsync();
            }
            finally { await db.Database.ExecuteSqlRawAsync("ENABLE TRIGGER dbo.TR_RolePermissions_Protect ON dbo.RolePermissions"); }
        }
    }

    /// <summary>Checks verified invitation acceptance, concurrent replay, and creation of only the intended membership.</summary>
    /// <returns>A task representing the asynchronous operation.</returns>
    [Fact]
    public async Task VerifiedNewIdentityAcceptsOnceWithoutCreatingAnotherOrganization()
    {
        var ownerProfile = Profile();
        var owner = await CreateUser(ownerProfile);
        var keys = new TestKeyProvider();
        var created = await Create(ownerProfile, owner.OrganizationId, "new@example.invalid", RoleCodes.Member,
            DateTimeOffset.UtcNow.AddDays(1), "accept-create", keys);
        var invitationId = created.Invitation!.Id;
        var token = await ReadToken(owner.OrganizationId, invitationId, keys);
        var invited = new IdentityProfile("https://issuer.example.invalid/", Guid.NewGuid().ToString(), "new@example.invalid", true, "New User");
        var unverified = invited with { EmailVerified = false };
        await Assert.ThrowsAsync<IdentityNotVerifiedException>(() => Accept(unverified, token));
        Assert.Equal(InvitationAcceptanceStatus.InvalidOrExpired, (await Accept(invited with { Email = "wrong@example.invalid" }, token)).Status);
        Assert.Equal(InvitationAcceptanceStatus.InvalidOrExpired,
            (await Accept(invited, InvitationToken.Encode(invitationId, RandomNumberGenerator.GetBytes(32)))).Status);
        var results = await Task.WhenAll(Accept(invited, token), Accept(invited, token));
        var accepted = Assert.Single(results, x => x.Status == InvitationAcceptanceStatus.Accepted);
        var replay = Assert.Single(results, x => x.Status == InvitationAcceptanceStatus.Replayed);
        Assert.Equal(accepted.UserId, replay.UserId);
        Assert.Equal(owner.OrganizationId, accepted.OrganizationId);
        Assert.Equal(InvitationAcceptanceStatus.InvalidOrExpired,
            (await Accept(invited with { Subject = Guid.NewGuid().ToString() }, token)).Status);

        await using var db = CreateContext();
        Assert.False(await db.Organizations.AnyAsync(x => x.OwnerUserId == accepted.UserId));
        Assert.Equal(1, await db.Memberships.CountAsync(x => x.UserId == accepted.UserId));
        Assert.Equal(RoleCodes.Member, (await db.Memberships.SingleAsync(x => x.UserId == accepted.UserId)).RoleCode);
        var invitation = await db.Invitations.SingleAsync(x => x.Id == invitationId);
        Assert.Equal("accepted", invitation.Status);
        Assert.Equal(accepted.UserId, invitation.AcceptedByUserId);
        Assert.False(await db.OutboxSecrets.AnyAsync(x => x.InvitationId == invitationId));
        Assert.Equal(1, await db.AuditRecords.CountAsync(x => x.OrganizationId == owner.OrganizationId && x.Action == "invitation.accepted"));
    }

    /// <summary>Checks existing-identity acceptance and rollback when the acceptance audit fails.</summary>
    /// <returns>A task representing the asynchronous operation.</returns>
    [Fact]
    public async Task ExistingIdentityAcceptsWithoutLinkingByEmailAndAuditFailureRollsBack()
    {
        var ownerProfile = Profile();
        var owner = await CreateUser(ownerProfile);
        var existingProfile = Profile() with { Email = "existing@example.invalid" };
        var existing = await CreateUser(existingProfile);
        var keys = new TestKeyProvider();
        var created = await Create(ownerProfile, owner.OrganizationId, existingProfile.Email, RoleCodes.Member,
            DateTimeOffset.UtcNow.AddDays(1), "existing-invite", keys);
        var invitationId = created.Invitation!.Id;
        var token = await ReadToken(owner.OrganizationId, invitationId, keys);
        await using var connection = new SqlConnection(fixture.ConnectionString);
        await connection.OpenAsync();
        await using (var setup = new SqlCommand("ALTER TABLE AuditRecords WITH NOCHECK ADD CONSTRAINT test_reject_invitation_accept CHECK (Action <> 'invitation.accepted')", connection))
            await setup.ExecuteNonQueryAsync();
        try
        {
            await Assert.ThrowsAsync<DbUpdateException>(() => Accept(existingProfile, token));
            await using var db = CreateContext();
            Assert.Equal("pending", (await db.Invitations.SingleAsync(x => x.Id == invitationId)).Status);
            Assert.True(await db.OutboxSecrets.AnyAsync(x => x.InvitationId == invitationId));
            Assert.False(await db.Memberships.AnyAsync(x => x.OrganizationId == owner.OrganizationId && x.UserId == existing.UserId));
            Assert.False(await db.AuditRecords.AnyAsync(x => x.OrganizationId == owner.OrganizationId && x.Action == "invitation.accepted"));
            Assert.Equal(1, await db.AuditRecords.CountAsync(x => x.OrganizationId == owner.OrganizationId && x.Action == "membership.created"));
        }
        finally
        {
            await using var cleanup = new SqlCommand("ALTER TABLE AuditRecords DROP CONSTRAINT test_reject_invitation_accept", connection);
            await cleanup.ExecuteNonQueryAsync();
        }
        var accepted = await Accept(existingProfile, token);
        Assert.Equal(InvitationAcceptanceStatus.Accepted, accepted.Status);
        Assert.Equal(existing.UserId, accepted.UserId);
        await using var finalDb = CreateContext();
        Assert.Equal(2, await finalDb.Memberships.CountAsync(x => x.UserId == existing.UserId));
        await finalDb.Memberships.Where(x => x.OrganizationId == owner.OrganizationId && x.UserId == existing.UserId).ExecuteDeleteAsync();
        Assert.Equal(InvitationAcceptanceStatus.InvalidOrExpired, (await Accept(existingProfile, token)).Status);
    }

    /// <summary>Checks inactive invitations cannot be accepted or create an external identity.</summary>
    /// <param name="state">The inactive state to exercise: expired or revoked.</param>
    /// <returns>A task representing the asynchronous operation.</returns>
    [Theory]
    [InlineData("expired")]
    [InlineData("revoked")]
    public async Task ExpiredOrRevokedInvitationsCannotBeAccepted(string state)
    {
        var ownerProfile = Profile();
        var owner = await CreateUser(ownerProfile);
        var keys = new TestKeyProvider();
        var created = await Create(ownerProfile, owner.OrganizationId, "target@example.invalid", RoleCodes.Member,
            DateTimeOffset.UtcNow.AddDays(1), "inactive-invite", keys);
        var id = created.Invitation!.Id;
        var token = await ReadToken(owner.OrganizationId, id, keys);
        await using (var db = CreateContext())
        {
            if (state == "expired")
                await db.Invitations.Where(x => x.Id == id).ExecuteUpdateAsync(set => set.SetProperty(x => x.ExpiresAt, DateTimeOffset.UtcNow.AddSeconds(-1)));
            else
                await db.Invitations.Where(x => x.Id == id).ExecuteUpdateAsync(set => set.SetProperty(x => x.Status, "revoked"));
        }
        var profile = Profile() with { Email = "target@example.invalid" };
        Assert.Equal(InvitationAcceptanceStatus.InvalidOrExpired, (await Accept(profile, token)).Status);
        await using var check = CreateContext();
        Assert.False(await check.ExternalIdentities.AnyAsync(x => x.Issuer == profile.Issuer && x.Subject == profile.Subject));
    }

    /// <summary>Checks matching email alone does not link an invitation to another external identity.</summary>
    /// <returns>A task representing the asynchronous operation.</returns>
    [Fact]
    public async Task MatchingEmailDoesNotLinkAnUnrelatedIdentity()
    {
        var ownerProfile = Profile();
        var owner = await CreateUser(ownerProfile);
        var existingProfile = Profile() with { Email = "shared@example.invalid" };
        var existing = await CreateUser(existingProfile);
        var invited = Profile() with { Email = existingProfile.Email };
        var keys = new TestKeyProvider();
        var created = await Create(ownerProfile, owner.OrganizationId, invited.Email, RoleCodes.Member,
            DateTimeOffset.UtcNow.AddDays(1), "shared-email", keys);
        var token = await ReadToken(owner.OrganizationId, created.Invitation!.Id, keys);
        var accepted = await Accept(invited, token);
        Assert.Equal(InvitationAcceptanceStatus.EmailAlreadyRegistered, accepted.Status);
        await using var db = CreateContext();
        Assert.Equal(existing.UserId, await db.ExternalIdentities.Where(x => x.Issuer == existingProfile.Issuer && x.Subject == existingProfile.Subject).Select(x => x.UserId).SingleAsync());
        Assert.False(await db.ExternalIdentities.AnyAsync(x => x.Issuer == invited.Issuer && x.Subject == invited.Subject));
        Assert.Equal("pending", (await db.Invitations.SingleAsync(x => x.Id == created.Invitation!.Id)).Status);
    }

    /// <summary>Serializes concurrent registration of different identities with the same verified email.</summary>
    /// <returns>A task representing the asynchronous operation.</returns>
    [Fact]
    public async Task ConcurrentOnboardingWithSameEmailCreatesOnlyOneIdentity()
    {
        var first = Profile();
        var second = Profile() with { Email = first.Email.ToUpperInvariant() };

        async Task<OnboardingResult?> TryCreate(IdentityProfile profile)
        {
            try
            {
                return await CreateUser(profile);
            }
            catch (EmailAlreadyRegisteredException)
            {
                return null;
            }
        }

        var results = await Task.WhenAll(TryCreate(first), TryCreate(second));
        Assert.Single(results, x => x is not null);
        Assert.Single(results, x => x is null);
        await using var db = CreateContext();
        Assert.Equal(1, await db.Users.CountAsync(x => x.NormalizedEmail == first.Email.ToUpperInvariant()));
        Assert.Equal(1, await db.ExternalIdentities.CountAsync(x => x.Issuer == first.Issuer &&
            (x.Subject == first.Subject || x.Subject == second.Subject)));
    }

    /// <summary>Checks concurrent invitation acceptance can be retried without duplicating an identity.</summary>
    /// <returns>A task representing the asynchronous operation.</returns>
    [Fact]
    public async Task ConcurrentInvitationsForOneNewIdentityCanBeRetriedWithoutDuplicateUsers()
    {
        var firstOwnerProfile = Profile();
        var secondOwnerProfile = Profile();
        var firstOwner = await CreateUser(firstOwnerProfile);
        var secondOwner = await CreateUser(secondOwnerProfile);
        var invited = Profile() with { Email = "concurrent@example.invalid" };
        var keys = new TestKeyProvider();
        var first = await Create(firstOwnerProfile, firstOwner.OrganizationId, invited.Email, RoleCodes.Member,
            DateTimeOffset.UtcNow.AddDays(1), "first-concurrent", keys);
        var second = await Create(secondOwnerProfile, secondOwner.OrganizationId, invited.Email, RoleCodes.Member,
            DateTimeOffset.UtcNow.AddDays(1), "second-concurrent", keys);
        var firstToken = await ReadToken(firstOwner.OrganizationId, first.Invitation!.Id, keys);
        var secondToken = await ReadToken(secondOwner.OrganizationId, second.Invitation!.Id, keys);
        var results = await Task.WhenAll(Accept(invited, firstToken), Accept(invited, secondToken));
        Assert.All(results, result => Assert.Contains(result.Status, new[] { InvitationAcceptanceStatus.Accepted, InvitationAcceptanceStatus.IdentityConflict }));
        Assert.Contains(results, result => result.Status == InvitationAcceptanceStatus.Accepted);
        if (results[0].Status == InvitationAcceptanceStatus.IdentityConflict) results[0] = await Accept(invited, firstToken);
        if (results[1].Status == InvitationAcceptanceStatus.IdentityConflict) results[1] = await Accept(invited, secondToken);

        Assert.All(results, result => Assert.Equal(InvitationAcceptanceStatus.Accepted, result.Status));
        Assert.Equal(results[0].UserId, results[1].UserId);
        await using var db = CreateContext();
        Assert.Equal(1, await db.ExternalIdentities.CountAsync(x => x.Issuer == invited.Issuer && x.Subject == invited.Subject));
        Assert.Equal(2, await db.Memberships.CountAsync(x => x.UserId == results[0].UserId));
    }

    /// <summary>Checks revocation authorization, version preconditions, secret removal, and auditing.</summary>
    /// <returns>A task representing the asynchronous operation.</returns>
    [Fact]
    public async Task RevocationRequiresTenantPermissionAndVersionAndRemovesDeliverySecret()
    {
        var ownerProfile = Profile();
        var owner = await CreateUser(ownerProfile);
        var outsiderProfile = Profile();
        var outsider = await CreateUser(outsiderProfile);
        var readerProfile = Profile();
        var reader = await CreateUser(readerProfile);
        await using (var db = CreateContext())
        {
            db.Memberships.Add(new Membership
            {
                Id = Guid.NewGuid(),
                OrganizationId = owner.OrganizationId,
                UserId = reader.UserId,
                RoleCode = RoleCodes.Member,
                IsActive = true
            });
            await db.SaveChangesAsync();
        }
        var keys = new TestKeyProvider();
        var created = await Create(ownerProfile, owner.OrganizationId, "revoke@example.invalid", RoleCodes.Member,
            DateTimeOffset.UtcNow.AddDays(1), "revoke-create", keys);
        var id = created.Invitation!.Id;
        var token = await ReadToken(owner.OrganizationId, id, keys);
        Assert.Equal(InvitationRevocationStatus.Inaccessible, (await Revoke(outsiderProfile, owner.OrganizationId, id, 0)).Status);
        Assert.Equal(InvitationRevocationStatus.Inaccessible, (await Revoke(outsiderProfile, outsider.OrganizationId, id, 0)).Status);
        Assert.Equal(InvitationRevocationStatus.Forbidden, (await Revoke(readerProfile, owner.OrganizationId, id, 0)).Status);
        Assert.Equal(InvitationRevocationStatus.PreconditionFailed, (await Revoke(ownerProfile, owner.OrganizationId, id, 1)).Status);
        var revoked = await Revoke(ownerProfile, owner.OrganizationId, id, 0);
        Assert.Equal(InvitationRevocationStatus.Revoked, revoked.Status);
        Assert.Equal(1, revoked.Version);
        Assert.Equal(InvitationRevocationStatus.PreconditionFailed, (await Revoke(ownerProfile, owner.OrganizationId, id, 0)).Status);
        Assert.Equal(InvitationRevocationStatus.AlreadyRevoked, (await Revoke(ownerProfile, owner.OrganizationId, id, 1)).Status);
        Assert.Equal(InvitationAcceptanceStatus.InvalidOrExpired, (await Accept(Profile() with { Email = "revoke@example.invalid" }, token)).Status);
        await using var verify = CreateContext();
        Assert.False(await verify.OutboxSecrets.AnyAsync(x => x.InvitationId == id));
        Assert.Equal(1, await verify.AuditRecords.CountAsync(x => x.OrganizationId == owner.OrganizationId && x.Action == "invitation.revoked"));
    }

    /// <summary>Checks revoking an expired invitation leaves its state and delivery secret unchanged.</summary>
    /// <returns>A task representing the asynchronous operation.</returns>
    [Fact]
    public async Task ExpiredInvitationIsNotRevokedAndItsDeliverySecretIsUnchanged()
    {
        var profile = Profile();
        var owner = await CreateUser(profile);
        var keys = new TestKeyProvider();
        var created = await Create(profile, owner.OrganizationId, "expired-revoke@example.invalid", RoleCodes.Member,
            DateTimeOffset.UtcNow.AddDays(1), "expired-revoke", keys);
        var id = created.Invitation!.Id;
        await using (var db = CreateContext())
            await db.Invitations.Where(x => x.Id == id).ExecuteUpdateAsync(set => set.SetProperty(x => x.ExpiresAt, DateTimeOffset.UtcNow.AddSeconds(-1)));

        var result = await Revoke(profile, owner.OrganizationId, id, 0);

        Assert.Equal(InvitationRevocationStatus.NotPending, result.Status);
        Assert.Null(result.Version);
        await using var verify = CreateContext();
        var invitation = await verify.Invitations.SingleAsync(x => x.Id == id);
        Assert.Equal("pending", invitation.Status);
        Assert.Equal(0, invitation.Version);
        Assert.True(await verify.OutboxSecrets.AnyAsync(x => x.InvitationId == id));
        Assert.False(await verify.AuditRecords.AnyAsync(x => x.OrganizationId == owner.OrganizationId && x.Action == "invitation.revoked"));
    }

    /// <summary>Checks concurrent acceptance and revocation produce one winning transition.</summary>
    /// <returns>A task representing the asynchronous operation.</returns>
    [Fact]
    public async Task ConcurrentRevocationAndAcceptanceHaveOneWinner()
    {
        var profile = Profile();
        var owner = await CreateUser(profile);
        var invited = Profile() with { Email = "race@example.invalid" };
        var keys = new TestKeyProvider();
        var created = await Create(profile, owner.OrganizationId, invited.Email, RoleCodes.Member,
            DateTimeOffset.UtcNow.AddDays(1), "race-create", keys);
        var id = created.Invitation!.Id;
        var token = await ReadToken(owner.OrganizationId, id, keys);
        var acceptance = Accept(invited, token);
        var revocation = Revoke(profile, owner.OrganizationId, id, 0);
        await Task.WhenAll(acceptance, revocation);
        var acceptanceResult = await acceptance;
        var revocationResult = await revocation;
        if (acceptanceResult.Status == InvitationAcceptanceStatus.Accepted)
            Assert.Equal(InvitationRevocationStatus.PreconditionFailed, revocationResult.Status);
        else
        {
            Assert.Equal(InvitationAcceptanceStatus.InvalidOrExpired, acceptanceResult.Status);
            Assert.Equal(InvitationRevocationStatus.Revoked, revocationResult.Status);
        }
        await using var db = CreateContext();
        Assert.False(await db.OutboxSecrets.AnyAsync(x => x.InvitationId == id));
    }

    /// <summary>Checks audit failure rolls back revocation and preserves the delivery secret.</summary>
    /// <returns>A task representing the asynchronous operation.</returns>
    [Fact]
    public async Task RevocationRollsBackWhenTheAuditWriteFails()
    {
        var profile = Profile();
        var owner = await CreateUser(profile);
        var keys = new TestKeyProvider();
        var created = await Create(profile, owner.OrganizationId, "rollback@example.invalid", RoleCodes.Member,
            DateTimeOffset.UtcNow.AddDays(1), "revoke-rollback", keys);
        var id = created.Invitation!.Id;
        await using var connection = new SqlConnection(fixture.ConnectionString);
        await connection.OpenAsync();
        await using (var setup = new SqlCommand("ALTER TABLE AuditRecords WITH NOCHECK ADD CONSTRAINT test_reject_invitation_revoke CHECK (Action <> 'invitation.revoked')", connection))
            await setup.ExecuteNonQueryAsync();
        try
        {
            await Assert.ThrowsAsync<DbUpdateException>(() => Revoke(profile, owner.OrganizationId, id, 0));
            await using var db = CreateContext();
            var invitation = await db.Invitations.SingleAsync(x => x.Id == id);
            Assert.Equal("pending", invitation.Status);
            Assert.Equal(0, invitation.Version);
            Assert.True(await db.OutboxSecrets.AnyAsync(x => x.InvitationId == id));
            Assert.False(await db.AuditRecords.AnyAsync(x => x.OrganizationId == owner.OrganizationId && x.Action == "invitation.revoked"));
        }
        finally
        {
            await using var cleanup = new SqlCommand("ALTER TABLE AuditRecords DROP CONSTRAINT test_reject_invitation_revoke", connection);
            await cleanup.ExecuteNonQueryAsync();
        }
    }

    private async Task<string> ReadToken(Guid organizationId, Guid invitationId, TestKeyProvider keys)
    {
        await using var db = CreateContext();
        var secret = await db.OutboxSecrets.SingleAsync(x => x.InvitationId == invitationId);
        var plaintext = await new InvitationSecretProtector(keys).UnprotectAsync(organizationId, invitationId, secret.MessageId,
            new ProtectedInvitationSecret(secret.KeyVersion, secret.Nonce, secret.Ciphertext, secret.Tag), CancellationToken.None);
        try { return InvitationToken.Encode(invitationId, plaintext); }
        finally { CryptographicOperations.ZeroMemory(plaintext); }
    }

    private async Task<InvitationAcceptanceResult> Accept(IdentityProfile profile, string token)
    {
        await using var db = CreateContext();
        return await new AcceptInvitationService(new TestIdentityProvider(profile), new InvitationAcceptanceStore(db, TimeProvider.System), TimeProvider.System)
            .AcceptAsync(profile.Issuer, profile.Subject, token, "test", true);
    }

    private async Task<InvitationRevocationResult> Revoke(IdentityProfile profile, Guid organizationId, Guid invitationId, long version)
    {
        await using var db = CreateContext();
        return await new RevokeInvitationService(new InvitationRevocationStore(db), TimeProvider.System)
            .RevokeAsync(profile.Issuer, profile.Subject, organizationId, invitationId, version, "test");
    }

    private async Task<InvitationCreationResult> Create(IdentityProfile profile, Guid organizationId, string email, string role,
        DateTimeOffset expires, string key, TestKeyProvider provider)
    {
        await using var db = CreateContext();
        var service = new CreateInvitationService(new InvitationCreationStore(db, new InvitationSecretProtector(provider), TimeProvider.System), TimeProvider.System);
        return await service.CreateAsync(new(profile.Issuer, profile.Subject, organizationId, email, role, expires, key, "test"));
    }

    private async Task<OnboardingResult> CreateUser(IdentityProfile profile)
    {
        await using var db = CreateContext();
        return await new OnboardingStore(db, TimeProvider.System).CreateAsync(profile, "Test", Guid.NewGuid().ToString("N"), "test", CancellationToken.None);
    }

    private IdentityDbContext CreateContext() => fixture.CreateContext();
    private static IdentityProfile Profile()
    {
        var id = Guid.NewGuid().ToString("N");
        return new("https://issuer.example.invalid/", id, $"{id}@example.invalid", true, "Test User");
    }

    private sealed class TestKeyProvider : IInvitationEncryptionKeyProvider
    {
        private readonly byte[] key = RandomNumberGenerator.GetBytes(32);
        private readonly TaskCompletionSource ready = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private int callers;
        /// <summary>Gets or sets whether active-key requests fail.</summary>
        public bool Fail { get; set; }
        /// <summary>Gets or sets whether two active-key requests synchronize.</summary>
        public bool Synchronize { get; set; }
        /// <summary>Gets or sets whether active-key requests wait for release.</summary>
        public bool Hold { get; set; }
        /// <summary>Signals when a held active-key request arrives.</summary>
        public TaskCompletionSource Requested { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        /// <summary>Releases held active-key requests.</summary>
        public TaskCompletionSource Release { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        /// <inheritdoc />
        public async Task<InvitationEncryptionKey> GetOwnedActiveKeyAsync(CancellationToken cancellationToken)
        {
            if (Fail) throw new InvitationEncryptionKeyUnavailableException("Key unavailable");
            if (Hold)
            {
                Requested.TrySetResult();
                await Release.Task.WaitAsync(TimeSpan.FromSeconds(15), cancellationToken);
            }
            if (Synchronize)
            {
                if (Interlocked.Increment(ref callers) == 2) ready.TrySetResult();
                await ready.Task.WaitAsync(TimeSpan.FromSeconds(15), cancellationToken);
            }
            return new InvitationEncryptionKey("v1", (byte[])key.Clone());
        }

        /// <inheritdoc />
        public Task<byte[]> GetOwnedKeyAsync(string version, CancellationToken cancellationToken)
        {
            Assert.Equal("v1", version);
            return Task.FromResult((byte[])key.Clone());
        }
    }

    private sealed class TestIdentityProvider(IdentityProfile profile) : IIdentityProvider
    {
        /// <inheritdoc />
        public Task<IdentityProfile> GetProfileAsync(String issuer, String subject, CancellationToken cancellationToken) => Task.FromResult(profile);
    }
}

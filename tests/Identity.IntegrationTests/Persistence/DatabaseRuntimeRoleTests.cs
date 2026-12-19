using System.Security.Cryptography;
using Identity.Application.Features.Invitations;
using Identity.Application.Features.Invitations.Accept;
using Identity.Application.Features.Invitations.Create;
using Identity.Application.Features.Invitations.Delivery;
using Identity.Application.Features.Invitations.Resend;
using Identity.Application.Features.Invitations.Revoke;
using Identity.Application.Features.Invitations.Secrets;
using Identity.Application.Features.Onboarding;
using Identity.Application.Features.Organizations.Create;
using Identity.Application.Features.Organizations.Update;
using Identity.Application.Identity;
using Identity.Application.ProviderLogs;
using Identity.Auth0;
using Identity.Domain;
using Identity.Infrastructure.Persistence.Database;
using Identity.Infrastructure.Persistence.Idempotency;
using Identity.Infrastructure.Persistence.Invitations;
using Identity.Infrastructure.Persistence.Invitations.Accept;
using Identity.Infrastructure.Persistence.Invitations.Create;
using Identity.Infrastructure.Persistence.Invitations.Delivery;
using Identity.Infrastructure.Persistence.Invitations.Resend;
using Identity.Infrastructure.Persistence.Onboarding;
using Identity.Infrastructure.Persistence.Operations;
using Identity.Infrastructure.Persistence.Organizations;
using Identity.Infrastructure.Persistence.Organizations.Update;
using Identity.Infrastructure.Persistence.Users;
using Identity.Infrastructure.Persistence.ProviderLogs;
using Identity.Infrastructure.Security;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace Identity.IntegrationTests.Persistence;

/// <summary>Integration tests for restricted API, worker, and provider database roles.</summary>
/// <param name="fixture">The shared database fixture used by the tests.</param>
[Collection(DatabaseCollection.Name)]
public sealed class DatabaseRuntimeRoleTests(DatabaseFixture fixture)
{
    private static readonly int[] SqlPermissionErrorNumbers = [229, 230, 262, 1088];

    /// <summary>Allows quota reservations without granting direct access to quota buckets.</summary>
    /// <returns>A task representing the asynchronous operation.</returns>
    [Fact]
    public async Task ApiRoleCanReserveSharedQuotaButCannotReadOrModifyBuckets()
    {
        await using var db = fixture.CreateContext();
        await db.Database.OpenConnectionAsync();
        await db.Database.ExecuteSqlRawAsync("DELETE FROM dbo.SharedRateLimitBuckets");
        await db.Database.ExecuteSqlRawAsync("EXECUTE AS USER = 'identity_api_test'");
        try
        {
            var result = await new SharedRateLimiter(db).TryAcquireAsync(1, RandomNumberGenerator.GetBytes(32),
                RandomNumberGenerator.GetBytes(32), null, 100, 100, 10000, CancellationToken.None);
            Assert.True(result.Allowed);
            foreach (var sql in new[]
            {
                "SELECT * FROM dbo.SharedRateLimitBuckets",
                "DELETE FROM dbo.SharedRateLimitBuckets",
                "UPDATE dbo.SharedRateLimitBuckets SET Hits = 0"
            })
                Assert.Contains((await Assert.ThrowsAsync<SqlException>(() => db.Database.ExecuteSqlRawAsync(sql))).Number,
                    SqlPermissionErrorNumbers);
        }
        finally
        {
            await db.Database.ExecuteSqlRawAsync("REVERT");
            await db.Database.CloseConnectionAsync();
        }
    }

    /// <summary>Processes invitation creation, acceptance, delivery, retry, completion, and expiry under restricted roles.</summary>
    /// <returns>A task representing the asynchronous operation.</returns>
    [Fact]
    public async Task RestrictedApiAndWorkerRolesProcessRealInvitationWork()
    {
        var profile = new IdentityProfile($"https://issuer-{Guid.NewGuid():N}.example.invalid/", Guid.NewGuid().ToString(), $"{Guid.NewGuid():N}@example.invalid", true, "Owner");
        await using var api = fixture.CreateContext();
        await api.Database.OpenConnectionAsync();
        await api.Database.ExecuteSqlRawAsync("EXECUTE AS USER = 'identity_api_test'");
        try
        {
            var owner = await new OnboardingStore(api, TimeProvider.System).CreateAsync(profile, "Owner", "setup", "test", CancellationToken.None);
            var protector = new InvitationSecretProtector(new TestKeys());
            var service = new CreateInvitationService(new InvitationCreationStore(api, protector, TimeProvider.System), TimeProvider.System);
            var result = await service.CreateAsync(new(profile.Issuer, profile.Subject, owner.OrganizationId, "recipient@example.invalid", RoleCodes.Member,
                DateTimeOffset.UtcNow.AddHours(1), "invite", "test"));
            Assert.Equal(InvitationCreationStatus.Created, result.Status);
            api.ChangeTracker.Clear();
            var resend = await new ResendInvitationService(new InvitationResendStore(api, protector), TimeProvider.System)
                .ResendAsync(new(profile.Issuer, profile.Subject, owner.OrganizationId, result.Invitation!.Id, 0, "resend", "test"));
            Assert.Equal(InvitationResendStatus.Queued, resend.Status);
            Assert.Equal(1, resend.Invitation!.Version);
            var expired = await service.CreateAsync(new(profile.Issuer, profile.Subject, owner.OrganizationId, "expired@example.invalid", RoleCodes.Member,
                DateTimeOffset.UtcNow.AddHours(1), "expired", "test"));
            Assert.Equal(InvitationCreationStatus.Created, expired.Status);
            await api.Invitations.Where(x => x.Id == expired.Invitation!.Id).ExecuteUpdateAsync(set => set.SetProperty(x => x.ExpiresAt, DateTimeOffset.UtcNow.AddMinutes(-1)));
            var accept = await service.CreateAsync(new(profile.Issuer, profile.Subject, owner.OrganizationId, "accept@example.invalid", RoleCodes.Member,
                DateTimeOffset.UtcNow.AddHours(1), "accept", "test"));
            Assert.Equal(InvitationCreationStatus.Created, accept.Status);
            var secret = await api.OutboxSecrets.AsNoTracking().SingleAsync(x => x.InvitationId == accept.Invitation!.Id);
            var tokenBytes = await protector.UnprotectAsync(owner.OrganizationId, accept.Invitation!.Id, secret.MessageId,
                new ProtectedInvitationSecret(secret.KeyVersion, secret.Nonce, secret.Ciphertext, secret.Tag), CancellationToken.None);
            try
            {
                var invitee = new IdentityProfile(profile.Issuer, Guid.NewGuid().ToString(), "accept@example.invalid", true, "Invitee");
                var accepted = await new AcceptInvitationService(new TestIdentityProvider(invitee), new InvitationAcceptanceStore(api, TimeProvider.System), TimeProvider.System)
                    .AcceptAsync(invitee.Issuer, invitee.Subject, InvitationToken.Encode(accept.Invitation.Id, tokenBytes), "test", true);
                Assert.Equal(InvitationAcceptanceStatus.Accepted, accepted.Status);
                Assert.Equal(invitee.Email, (await new CurrentUserStore(api).FindAsync(invitee.Issuer, invitee.Subject, CancellationToken.None))!.DisplayName);
            }
            finally { CryptographicOperations.ZeroMemory(tokenBytes); }

            await using var worker = fixture.CreateContext();
            await worker.Database.OpenConnectionAsync();
            await worker.Database.ExecuteSqlRawAsync("EXECUTE AS USER = 'identity_worker_test'");
            try
            {
                var store = new InvitationDeliveryStore(worker);
                var lease = Assert.Single(await store.ClaimAsync("worker", 10, 3, TimeSpan.FromMinutes(1), CancellationToken.None),
                    x => x.InvitationId == result.Invitation!.Id);
                var content = await store.ReadAsync(lease, CancellationToken.None);
                Assert.NotNull(content);
                Assert.Equal("recipient@example.invalid", content.RecipientEmail);
                Assert.Equal("Owner", content.OrganizationName);
                Assert.Equal(InvitationDeliveryRetryResult.Scheduled, await store.RetryAsync(lease, 3, TimeSpan.Zero, false, "retry", CancellationToken.None));
                var retry = Assert.Single(await store.ClaimAsync("worker", 10, 3, TimeSpan.FromMinutes(1), CancellationToken.None),
                    x => x.InvitationId == result.Invitation!.Id);
                Assert.True(await store.CompleteAsync(retry, CancellationToken.None));
                Assert.False(await store.CompleteAsync(retry, CancellationToken.None));
                var cleanup = new OperationalCleanupStore(worker);
                while (await api.Invitations.AsNoTracking().AnyAsync(x => x.Id == expired.Invitation!.Id && x.Status == "pending"))
                    Assert.True(await cleanup.ExpireInvitationsAsync(10, CancellationToken.None) > 0);
                await Assert.ThrowsAsync<SqlException>(() => worker.Database.ExecuteSqlRawAsync("EXEC dbo.usp_ReplayFailedInvitationDelivery @OrganizationId=NULL, @ResourceId=NULL, @Kind=N'invitation', @Reason=N'test'"));
            }
            finally { await worker.Database.ExecuteSqlRawAsync("REVERT"); await worker.Database.CloseConnectionAsync(); }
            Assert.Equal("expired", (await api.Invitations.AsNoTracking().SingleAsync(x => x.Id == expired.Invitation!.Id)).Status);
        }
        finally { await api.Database.ExecuteSqlRawAsync("REVERT"); await api.Database.CloseConnectionAsync(); }
    }

    /// <summary>Allows authorized API workflows while denying direct core-table and audit mutations.</summary>
    /// <returns>A task representing the asynchronous operation.</returns>
    [Fact]
    public async Task ApiRoleRunsAuthorizedWorkflowsButCannotDirectlyMutateCoreOrAudit()
    {
        await using var db = fixture.CreateContext();
        await db.Database.OpenConnectionAsync();
        await db.Database.ExecuteSqlRawAsync("EXECUTE AS USER = 'identity_api_test'");
        try
        {
            var profile = new IdentityProfile("https://issuer.example.invalid/", Guid.NewGuid().ToString(), $"{Guid.NewGuid():N}@example.invalid", true, "User");
            var result = await new OnboardingStore(db, TimeProvider.System).CreateAsync(profile, "Owner", "onboarding", "test", CancellationToken.None);
            db.ChangeTracker.Clear();
            var userStore = new CurrentUserStore(db);
            Assert.Equal(profile.Email, (await userStore.FindAsync(profile.Issuer, profile.Subject, CancellationToken.None))!.DisplayName);
            Assert.True(await userStore.UpdateDisplayNameAsync(profile.Issuer, profile.Subject, "New name", CancellationToken.None));
            Assert.Equal("New name", (await userStore.FindAsync(profile.Issuer, profile.Subject, CancellationToken.None))!.DisplayName);
            Assert.False(await userStore.UpdateDisplayNameAsync(profile.Issuer, "unknown", "Other", CancellationToken.None));
            Assert.Equal(OrganizationUpdateStatus.Updated, (await new UpdateOrganizationService(new OrganizationUpdateStore(db, TimeProvider.System))
                .RenameAsync(profile.Issuer, profile.Subject, result.OrganizationId, "Updated", 0, "test", CancellationToken.None)).Status);
            foreach (var sql in new[]
            {
                "UPDATE dbo.Users SET Email = N'forbidden'", "DELETE FROM dbo.AuditRecords", "TRUNCATE TABLE dbo.AuditRecords",
                "SELECT * FROM dbo.ProviderIngestionCheckpoints", "SELECT * FROM dbo.ProviderEventReceipts",
                "EXEC dbo.usp_GetProviderCheckpointHealth", "EXEC dbo.usp_ReplayFailedInvitationDelivery", "EXEC dbo.usp_ReplayProviderLogs",
                "EXEC dbo.usp_ReconcileProviderReceipts", "CREATE TABLE dbo.runtime_forbidden (Id int)"
            })
                Assert.Contains((await Assert.ThrowsAsync<SqlException>(() => db.Database.ExecuteSqlRawAsync(sql))).Number, SqlPermissionErrorNumbers);
        }
        finally
        {
            await db.Database.ExecuteSqlRawAsync("REVERT");
            await db.Database.CloseConnectionAsync();
        }
    }

    /// <summary>Provides stable test encryption key material to invitation services.</summary>
    private sealed class TestKeys : IInvitationEncryptionKeyProvider
    {
        private readonly byte[] key = RandomNumberGenerator.GetBytes(32);
        /// <summary>Returns a copy of the active test encryption key.</summary>
        /// <param name="cancellationToken">The cancellation token for the key lookup.</param>
        /// <returns>The active key and its version.</returns>
        public Task<InvitationEncryptionKey> GetOwnedActiveKeyAsync(CancellationToken cancellationToken) => Task.FromResult(new InvitationEncryptionKey("v1", (byte[])key.Clone()));
        /// <summary>Returns a copy of the requested test encryption key.</summary>
        /// <param name="version">The key version to retrieve.</param>
        /// <param name="cancellationToken">The cancellation token for the key lookup.</param>
        /// <returns>A copy of the key material.</returns>
        public Task<byte[]> GetOwnedKeyAsync(string version, CancellationToken cancellationToken) => Task.FromResult((byte[])key.Clone());
    }

    /// <summary>Provides a fixed identity profile for invitation acceptance tests.</summary>
    /// <param name="profile">The identity profile returned by this provider.</param>
    private sealed class TestIdentityProvider(IdentityProfile profile) : IIdentityProvider
    {
        /// <summary>Returns the configured profile for the requested identity.</summary>
        /// <param name="issuer">The identity issuer requested by the caller.</param>
        /// <param name="subject">The identity subject requested by the caller.</param>
        /// <param name="cancellationToken">The cancellation token for the lookup.</param>
        /// <returns>The configured identity profile.</returns>
        public Task<IdentityProfile> GetProfileAsync(string issuer, string subject, CancellationToken cancellationToken) => Task.FromResult(profile);
    }

    /// <summary>Verifies worker and provider roles can use only their designated data and procedures.</summary>
    /// <returns>A task representing the asynchronous operation.</returns>
    [Fact]
    public async Task WorkerAndProviderRolesAreSeparated()
    {
        await using var worker = fixture.CreateContext();
        await worker.Database.OpenConnectionAsync();
        await worker.Database.ExecuteSqlRawAsync("EXECUTE AS USER = 'identity_worker_test'");
        try
        {
            Assert.Single(await new OperationalMonitorStore(worker).ReadAsync(CancellationToken.None));
            await new AuditHealthMonitorStore(worker).ReadAsync(CancellationToken.None);
            await new OperationalCleanupStore(worker).DeleteExpiredIdempotencyAsync(1, CancellationToken.None);
            await new OperationalCleanupStore(worker).ExpireInvitationsAsync(1, CancellationToken.None);
            await new InvitationDeliveryStore(worker).ClaimAsync("test", 1, 2, TimeSpan.FromSeconds(30), CancellationToken.None);
            await new ProviderCheckpointMonitorStore(worker).ReadAsync(CancellationToken.None);
            foreach (var sql in new[]
            {
                "SELECT * FROM dbo.Users", "SELECT * FROM dbo.AuditRecords", "SELECT * FROM dbo.ProviderIngestionCheckpoints",
                "SELECT * FROM dbo.ProviderEventReceipts", "UPDATE dbo.Organizations SET Name = Name",
                "UPDATE dbo.AuditRecords SET Action = N'bad'", "TRUNCATE TABLE dbo.AuditRecords",
                "EXEC dbo.usp_ReplayFailedInvitationDelivery", "EXEC dbo.usp_ReplayProviderLogs", "EXEC dbo.usp_ReconcileProviderReceipts",
                "CREATE TABLE dbo.runtime_forbidden (Id int)"
            })
                Assert.Contains((await Assert.ThrowsAsync<SqlException>(() => worker.Database.ExecuteSqlRawAsync(sql))).Number, SqlPermissionErrorNumbers);
        }
        finally { await worker.Database.ExecuteSqlRawAsync("REVERT"); await worker.Database.CloseConnectionAsync(); }

        await using var provider = fixture.CreateContext();
        await provider.Database.OpenConnectionAsync();
        await provider.Database.ExecuteSqlRawAsync("EXECUTE AS USER = 'identity_provider_test'");
        try
        {
            var issuer = $"https://provider-{Guid.NewGuid():N}.example.invalid/";
            var store = new ProviderLogStore(provider, TimeProvider.System, new Auth0ProviderLogUrlValidator());
            var checkpoint = await store.GetOrCreateAsync(issuer, issuer + "api/v2/logs?from=start&take=100", CancellationToken.None);
            Assert.True(await store.CommitAsync(issuer, checkpoint, new ProviderLogPage(issuer + "api/v2/logs?from=next&take=100",
                [new ProviderLogEvent("one", ProviderLogEventKind.LoginSucceeded, "unknown", DateTimeOffset.UtcNow)]), CancellationToken.None));
            foreach (var sql in new[]
            {
                "SELECT * FROM dbo.Users", "SELECT * FROM dbo.AuditRecords", "EXEC dbo.usp_GetProviderCheckpointHealth",
                "EXEC dbo.usp_ReplayFailedInvitationDelivery", "EXEC dbo.usp_ReplayProviderLogs", "EXEC dbo.usp_ReconcileProviderReceipts"
            })
                Assert.Contains((await Assert.ThrowsAsync<SqlException>(() => provider.Database.ExecuteSqlRawAsync(sql))).Number, SqlPermissionErrorNumbers);
        }
        finally { await provider.Database.ExecuteSqlRawAsync("REVERT"); await provider.Database.CloseConnectionAsync(); }
    }
}

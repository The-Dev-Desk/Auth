using System.Security.Cryptography;
using System.Text.Json;
using Identity.Application.Features.Onboarding;
using Identity.Application.Identity;
using Identity.Infrastructure.Persistence.Database;
using Identity.Infrastructure.Persistence.Entities;
using Identity.Infrastructure.Persistence.Onboarding;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace Identity.IntegrationTests.Operations;

/// <summary>Integration tests for replaying failed invitation delivery.</summary>
/// <param name="fixture">The shared database fixture used by the tests.</param>
public sealed class OperationalReplayTests(DatabaseFixture fixture) : IClassFixture<DatabaseFixture>
{
    /// <summary>Replays only eligible failed delivery while preserving the encrypted invitation secret.</summary>
    /// <returns>A task representing the asynchronous operation.</returns>
    [Fact]
    public async Task ReplaysOnlyUnexpiredFailedInvitationDeliveryAndPreservesSecret()
    {
        var profile = new IdentityProfile("https://issuer.example.invalid/", Guid.NewGuid().ToString(), $"{Guid.NewGuid():N}@example.invalid", true, "Owner");
        await using var db = Context();
        var owner = await new OnboardingStore(db, TimeProvider.System).CreateAsync(profile, "Owner", "invitation-replay", "test", CancellationToken.None);
        var invitationId = Guid.NewGuid();
        var messageId = Guid.NewGuid();
        var expiresAt = DateTimeOffset.UtcNow.AddHours(1);
        var ciphertext = RandomNumberGenerator.GetBytes(32);
        db.Invitations.Add(new Invitation
        {
            Id = invitationId,
            OrganizationId = owner.OrganizationId,
            CreatedByUserId = owner.UserId,
            Email = "invitee@example.invalid",
            NormalizedEmail = "INVITEE@EXAMPLE.INVALID",
            RoleCode = "Member",
            TokenHash = RandomNumberGenerator.GetBytes(32),
            Status = "pending",
            ExpiresAt = expiresAt
        });
        db.OutboxSecrets.Add(new OutboxSecret
        {
            MessageId = messageId,
            OrganizationId = owner.OrganizationId,
            InvitationId = invitationId,
            KeyVersion = "test",
            Nonce = new byte[12],
            Ciphertext = ciphertext,
            Tag = new byte[16],
            ExpiresAt = expiresAt,
            DeliveryStatus = "failed",
            DeliveryAttempts = 5,
            DeliveryLastError = "provider_failure"
        });
        await db.SaveChangesAsync();
        await using var connection = new SqlConnection(fixture.ConnectionString);
        await connection.OpenAsync();
        async Task<bool> Replay()
        {
            await using var command = new SqlCommand("EXEC dbo.usp_ReplayFailedInvitationDelivery @OrganizationId=@tenant, @ResourceId=@id, @Kind='invitation', @Reason='provider recovered'", connection);
            command.Parameters.AddWithValue("tenant", owner.OrganizationId);
            command.Parameters.AddWithValue("id", messageId);
            return (bool)(await command.ExecuteScalarAsync())!;
        }

        await db.OutboxSecrets.Where(x => x.MessageId == messageId).ExecuteUpdateAsync(set => set.SetProperty(x => x.ExpiresAt, DateTimeOffset.UtcNow.AddMinutes(-1)));
        Assert.False(await Replay());
        await db.OutboxSecrets.Where(x => x.MessageId == messageId).ExecuteUpdateAsync(set => set.SetProperty(x => x.ExpiresAt, expiresAt));
        await db.Invitations.Where(x => x.Id == invitationId).ExecuteUpdateAsync(set => set.SetProperty(x => x.ExpiresAt, DateTimeOffset.UtcNow.AddMinutes(-1)));
        Assert.False(await Replay());
        await db.Invitations.Where(x => x.Id == invitationId).ExecuteUpdateAsync(set => set.SetProperty(x => x.ExpiresAt, expiresAt).SetProperty(x => x.Status, "revoked"));
        Assert.False(await Replay());
        await db.Invitations.Where(x => x.Id == invitationId).ExecuteUpdateAsync(set => set.SetProperty(x => x.Status, "pending"));
        await db.Organizations.Where(x => x.Id == owner.OrganizationId).ExecuteUpdateAsync(set => set.SetProperty(x => x.Status, "disabled"));
        Assert.False(await Replay());
        await db.Organizations.Where(x => x.Id == owner.OrganizationId).ExecuteUpdateAsync(set => set.SetProperty(x => x.Status, "active"));
        await using (var locking = new SqlConnection(fixture.ConnectionString))
        {
            await locking.OpenAsync();
            await using var transaction = (SqlTransaction)await locking.BeginTransactionAsync();
            await using (var lockTenant = new SqlCommand("SELECT Id FROM dbo.Organizations WITH (UPDLOCK, HOLDLOCK) WHERE Id = @id", locking, transaction))
            {
                lockTenant.Parameters.AddWithValue("id", owner.OrganizationId);
                await lockTenant.ExecuteScalarAsync();
            }
            await using var sessionId = new SqlCommand("SELECT @@SPID", connection);
            var replaySessionId = Convert.ToInt32(await sessionId.ExecuteScalarAsync());
            var replay = Replay();
            await using var isBlocked = new SqlCommand("SELECT COUNT(*) FROM sys.dm_exec_requests WHERE session_id = @pid AND blocking_session_id <> 0", locking, transaction);
            isBlocked.Parameters.AddWithValue("pid", replaySessionId);
            var blocked = false;
            for (var attempt = 0; attempt < 100 && !blocked; attempt++)
            {
                blocked = (int)(await isBlocked.ExecuteScalarAsync())! > 0;
                if (!blocked) await Task.Delay(20);
            }
            Assert.True(blocked);
            await Task.Delay(TimeSpan.FromSeconds(1));
            await using (var expire = new SqlCommand("UPDATE dbo.Invitations SET ExpiresAt = DATEADD(millisecond, -100, SYSUTCDATETIME()) WHERE Id = @id", locking, transaction))
            {
                expire.Parameters.AddWithValue("id", invitationId);
                await expire.ExecuteNonQueryAsync();
            }
            await transaction.CommitAsync();
            Assert.False(await replay);
        }
        await db.Invitations.Where(x => x.Id == invitationId).ExecuteUpdateAsync(set => set.SetProperty(x => x.ExpiresAt, expiresAt));
        await db.OutboxSecrets.Where(x => x.MessageId == messageId).ExecuteUpdateAsync(set => set
            .SetProperty(x => x.DeliveryStatus, "processing").SetProperty(x => x.DeliveryLeaseOwner, "test-worker")
            .SetProperty(x => x.DeliveryLeaseUntil, DateTimeOffset.UtcNow.AddMinutes(1)));
        Assert.False(await Replay());
        Assert.Equal("test-worker", (await db.OutboxSecrets.AsNoTracking().SingleAsync(x => x.MessageId == messageId)).DeliveryLeaseOwner);
        await db.OutboxSecrets.Where(x => x.MessageId == messageId).ExecuteUpdateAsync(set => set
            .SetProperty(x => x.DeliveryStatus, "failed").SetProperty(x => x.DeliveryLeaseOwner, (string?)null)
            .SetProperty(x => x.DeliveryLeaseUntil, (DateTimeOffset?)null));
        Assert.True(await Replay());
        Assert.False(await Replay());
        var secret = await db.OutboxSecrets.AsNoTracking().SingleAsync(x => x.MessageId == messageId);
        Assert.Equal("pending", secret.DeliveryStatus);
        Assert.Equal(0, secret.DeliveryAttempts);
        Assert.Null(secret.DeliveryLastError);
        Assert.Equal(ciphertext, secret.Ciphertext);
        var audit = await db.AuditRecords.AsNoTracking().Where(x => x.Action == "outbox.replay_requested" && x.TargetId == messageId.ToString()).ToArrayAsync();
        Assert.Equal(8, audit.Length);
        Assert.Single(audit, x => JsonDocument.Parse(x.AfterJson!).RootElement.GetProperty("replayed").GetBoolean());
        Assert.All(audit, x => Assert.Equal("invitation", x.TargetType));

        async Task<bool> ReplayRequest(Guid tenant, string kind, string reason)
        {
            await using var command = new SqlCommand("EXEC dbo.usp_ReplayFailedInvitationDelivery @OrganizationId=@tenant, @ResourceId=@id, @Kind=@kind, @Reason=@reason", connection);
            command.Parameters.AddWithValue("tenant", tenant);
            command.Parameters.AddWithValue("id", messageId);
            command.Parameters.AddWithValue("kind", kind);
            command.Parameters.AddWithValue("reason", reason);
            return (bool)(await command.ExecuteScalarAsync())!;
        }
        Assert.False(await ReplayRequest(Guid.NewGuid(), "invitation", "wrong tenant"));
        Assert.Equal(51020, (await Assert.ThrowsAsync<SqlException>(() => ReplayRequest(owner.OrganizationId, "outbox", "retired"))).Number);
        Assert.Equal(51020, (await Assert.ThrowsAsync<SqlException>(() => ReplayRequest(owner.OrganizationId, "webhook", "retired"))).Number);
        Assert.Equal(51020, (await Assert.ThrowsAsync<SqlException>(() => ReplayRequest(owner.OrganizationId, "invitation", " "))).Number);
        await using var privileges = new SqlCommand("EXECUTE AS USER = 'identity_api_test'; SELECT HAS_PERMS_BY_NAME('dbo.usp_ReplayFailedInvitationDelivery', 'OBJECT', 'EXECUTE'); REVERT;", connection);
        Assert.Equal(0, (int)(await privileges.ExecuteScalarAsync())!);

        await db.OutboxSecrets.Where(x => x.MessageId == messageId).ExecuteUpdateAsync(set => set
            .SetProperty(x => x.DeliveryStatus, "failed").SetProperty(x => x.DeliveryAttempts, 3).SetProperty(x => x.DeliveryLastError, "failure"));
        await using (var setup = new SqlCommand("ALTER TABLE AuditRecords WITH NOCHECK ADD CONSTRAINT test_reject_replay CHECK (Action <> 'outbox.replay_requested')", connection))
            await setup.ExecuteNonQueryAsync();
        try
        {
            await Assert.ThrowsAsync<SqlException>(() => Replay());
            var unchanged = await db.OutboxSecrets.AsNoTracking().SingleAsync(x => x.MessageId == messageId);
            Assert.Equal("failed", unchanged.DeliveryStatus);
            Assert.Equal(3, unchanged.DeliveryAttempts);
            Assert.Equal("failure", unchanged.DeliveryLastError);
        }
        finally
        {
            await using var cleanup = new SqlCommand("ALTER TABLE AuditRecords DROP CONSTRAINT test_reject_replay", connection);
            await cleanup.ExecuteNonQueryAsync();
        }
    }

    private IdentityDbContext Context() => fixture.CreateContext();
}

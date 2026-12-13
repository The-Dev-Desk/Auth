using Auth.Application.Features.Onboarding;
using Auth.Application.Identity;
using Auth.Infrastructure.Persistence.Database;
using Auth.Infrastructure.Persistence.Entities;
using Auth.Infrastructure.Persistence.Onboarding;
using Auth.Infrastructure.Persistence.Operations;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace Auth.IntegrationTests.Operations;

/// <summary>Integration tests for invitation-delivery queue monitoring.</summary>
/// <param name="fixture">The shared database fixture used by the tests.</param>
public sealed class OperationalMonitorTests(DatabaseFixture fixture) : IClassFixture<DatabaseFixture>
{
    /// <summary>Counts due or abandoned invitation work separately from dead letters and excludes disabled tenants.</summary>
    [Fact]
    public async Task InvitationCountsOnlyDueOrAbandonedWorkAndSeparatelyCountsDeadLetters()
    {
        await using var db = fixture.CreateContext();
        var profile = new IdentityProfile("https://issuer.example.invalid/", Guid.NewGuid().ToString(), "owner@example.invalid", true, "Owner");
        var owner = await new OnboardingStore(db, TimeProvider.System).CreateAsync(profile, "Owner", "queue-monitor", "test", CancellationToken.None);
        var now = DateTimeOffset.UtcNow;
        void AddDelivery(string status, DateTimeOffset availableAt, DateTimeOffset? leaseUntil = null, bool expired = false)
        {
            var invitationId = Guid.NewGuid();
            var messageId = Guid.NewGuid();
            var email = $"{invitationId:N}@example.invalid";
            var expiresAt = expired ? now.AddMinutes(-1) : now.AddDays(1);
            db.Invitations.Add(new Invitation
            {
                Id = invitationId,
                OrganizationId = owner.OrganizationId,
                Email = email,
                NormalizedEmail = email,
                RoleCode = "User",
                CreatedByUserId = owner.UserId,
                TokenHash = Guid.NewGuid().ToByteArray().Concat(Guid.NewGuid().ToByteArray()).ToArray(),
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
                Ciphertext = new byte[32],
                Tag = new byte[16],
                ExpiresAt = expiresAt,
                DeliveryStatus = status,
                DeliveryAvailableAt = availableAt,
                DeliveryLeaseOwner = status == "processing" ? "worker" : null,
                DeliveryLeaseUntil = leaseUntil
            });
        }
        AddDelivery("pending", now.AddMinutes(-20));
        AddDelivery("pending", now.AddHours(1));
        AddDelivery("processing", now.AddDays(-1), now.AddMinutes(-5));
        AddDelivery("processing", now.AddDays(-1), now.AddMinutes(5));
        AddDelivery("failed", now.AddDays(-1));
        AddDelivery("pending", now.AddDays(-1), expired: true);
        await db.SaveChangesAsync();
        var queues = (await new OperationalMonitorStore(db).ReadAsync(CancellationToken.None)).ToDictionary(x => x.Queue);
        Assert.Single(queues);
        Assert.Equal(2, queues["invitation"].Due);
        Assert.Equal(1, queues["invitation"].DeadLettered);
        Assert.True(queues["invitation"].OldestDueSeconds >= 1199);
        await db.Organizations.Where(x => x.Id == owner.OrganizationId).ExecuteUpdateAsync(set => set.SetProperty(x => x.Status, "disabled"));
        var disabled = Assert.Single(await new OperationalMonitorStore(db).ReadAsync(CancellationToken.None));
        Assert.Equal(0, disabled.Due);
        Assert.Equal(1, disabled.DeadLettered);
        Assert.Equal(0, disabled.OldestDueSeconds);
    }
}

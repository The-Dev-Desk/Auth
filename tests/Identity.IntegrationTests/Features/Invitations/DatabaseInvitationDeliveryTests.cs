using Identity.Application.Features.Invitations.Delivery;
using Identity.Domain;
using Identity.Infrastructure.Persistence.Database;
using Identity.Infrastructure.Persistence.Entities;
using Identity.Infrastructure.Persistence.Invitations;
using Identity.Infrastructure.Persistence.Invitations.Delivery;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace Identity.IntegrationTests.Features.Invitations;

/// <summary>Verifies invitation delivery leases against the database.</summary>
/// <param name="fixture">The isolated database fixture.</param>
public sealed class DatabaseInvitationDeliveryTests(DatabaseFixture fixture) : IClassFixture<DatabaseFixture>
{
    /// <summary>Checks exclusive claims and lease fencing for delivery completion and retries.</summary>
    /// <returns>A task representing the asynchronous operation.</returns>
    [Fact]
    public async Task ClaimsAreExclusiveAndLeasesFenceCompletionAndRetries()
    {
        var userId = Guid.NewGuid();
        var organizationId = Guid.NewGuid();
        var invitationIds = new[] { Guid.NewGuid(), Guid.NewGuid() };
        try
        {
            await using (var db = fixture.CreateContext())
            {
                db.Add(new User { Id = userId, Status = "active", Email = "owner@example.invalid", NormalizedEmail = "OWNER@EXAMPLE.INVALID" });
                db.Add(new Organization { Id = organizationId, Name = "Example", Status = "active", OwnerUserId = userId });
                db.Add(new Membership { Id = Guid.NewGuid(), OrganizationId = organizationId, UserId = userId, RoleCode = RoleCodes.Owner, IsActive = true });
                foreach (var invitationId in invitationIds)
                {
                    var email = $"{invitationId:N}@example.invalid";
                    db.Add(new Invitation
                    {
                        Id = invitationId,
                        OrganizationId = organizationId,
                        Email = email,
                        NormalizedEmail = email.ToUpperInvariant(),
                        RoleCode = RoleCodes.Member,
                        CreatedByUserId = userId,
                        TokenHash = new byte[32],
                        Status = "pending",
                        ExpiresAt = DateTimeOffset.UtcNow.AddDays(1)
                    });
                    db.Add(new OutboxSecret
                    {
                        MessageId = Guid.NewGuid(),
                        OrganizationId = organizationId,
                        InvitationId = invitationId,
                        KeyVersion = "v1",
                        Nonce = new byte[12],
                        Ciphertext = new byte[32],
                        Tag = new byte[16],
                        ExpiresAt = DateTimeOffset.UtcNow.AddDays(1),
                        DeliveryAvailableAt = DateTimeOffset.UtcNow.AddMinutes(-1)
                    });
                }

                await db.SaveChangesAsync();
            }

            async Task<IReadOnlyList<LeasedInvitationDelivery>> ClaimAsync(string worker)
            {
                await using var db = fixture.CreateContext();
                return await new InvitationDeliveryStore(db).ClaimAsync(worker, 1, 2, TimeSpan.FromSeconds(30), CancellationToken.None);
            }

            var claimed = await Task.WhenAll(ClaimAsync("one"), ClaimAsync("two"));
            var leases = claimed.SelectMany(x => x).ToList();
            while (leases.Count < 2)
            {
                var remaining = await ClaimAsync("remaining");
                Assert.NotEmpty(remaining);
                leases.AddRange(remaining);
            }
            Assert.Equal(2, leases.Count);
            Assert.Equal(invitationIds.Order(), leases.Select(x => x.InvitationId).Order());
            Assert.Empty(await ClaimAsync("other"));

            await using (var db = fixture.CreateContext())
            {
                var store = new InvitationDeliveryStore(db);
                var content = await store.ReadAsync(leases[0], CancellationToken.None);
                Assert.NotNull(content);
                var trailing = new LeasedInvitationDelivery(leases[0].MessageId, organizationId, leases[0].InvitationId, leases[0].LeaseOwner + " ", leases[0].Attempts);
                Assert.Null(await store.ReadAsync(trailing, CancellationToken.None));
                Assert.False(await store.CompleteAsync(trailing, CancellationToken.None));
                Assert.Equal(InvitationDeliveryRetryResult.LeaseLost, await store.RetryAsync(trailing, 2, TimeSpan.Zero, false, "temporary", CancellationToken.None));
                Assert.Equal(InvitationDeliveryRetryResult.Scheduled, await store.RetryAsync(leases[0], 2, TimeSpan.Zero, false, "temporary", CancellationToken.None));
                Assert.True(await store.CompleteAsync(leases[1], CancellationToken.None));
                Assert.False(await store.CompleteAsync(leases[1], CancellationToken.None));
            }

            var retry = Assert.Single(await ClaimAsync("retry"));
            Assert.Equal(2, retry.Attempts);
            Assert.Equal(leases[0].MessageId, retry.MessageId);
            Assert.NotEqual(leases[0].LeaseOwner, retry.LeaseOwner);
            await using (var db = fixture.CreateContext())
            {
                var store = new InvitationDeliveryStore(db);
                Assert.False(await store.CompleteAsync(leases[0], CancellationToken.None));
                Assert.Equal(InvitationDeliveryRetryResult.DeadLettered, await store.RetryAsync(retry, 2, TimeSpan.Zero, false, "temporary", CancellationToken.None));
                Assert.Equal("failed", (await db.Set<OutboxSecret>().SingleAsync(x => x.MessageId == retry.MessageId)).DeliveryStatus);
                await db.Set<OutboxSecret>().Where(x => x.MessageId == retry.MessageId)
                    .ExecuteUpdateAsync(set => set.SetProperty(x => x.ExpiresAt, DateTimeOffset.UtcNow.AddSeconds(-1)));
                Assert.Equal(1, await store.DeleteExpiredSecretsAsync(100, CancellationToken.None));
            }
        }
        finally
        {
            await using var db = fixture.CreateContext();
            await db.Set<OutboxSecret>().Where(x => x.OrganizationId == organizationId).ExecuteDeleteAsync();
            await db.Set<Invitation>().Where(x => x.OrganizationId == organizationId).ExecuteDeleteAsync();
            await db.Set<Membership>().Where(x => x.OrganizationId == organizationId).ExecuteDeleteAsync();
            await db.Set<Organization>().Where(x => x.Id == organizationId).ExecuteDeleteAsync();
            await db.Set<User>().Where(x => x.Id == userId).ExecuteDeleteAsync();
        }
    }
}

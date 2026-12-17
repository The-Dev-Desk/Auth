using Identity.Infrastructure.Persistence;
using Identity.Infrastructure.Persistence.Entities;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace Identity.IntegrationTests.Persistence;

/// <summary>Integration tests for ordinal database identity comparisons.</summary>
/// <param name="fixture">The shared database fixture used by the tests.</param>
[Collection(DatabaseCollection.Name)]
public sealed class DatabaseOrdinalIdentityTests(DatabaseFixture fixture)
{
    private static readonly int[] DuplicateKeyErrorNumbers = [2601, 2627];

    /// <summary>Preserves case, trailing spaces, and UTF-8 length distinctions for external identity subjects.</summary>
    /// <returns>A task representing the asynchronous operation.</returns>
    [Fact]
    public async Task ExternalIdentityComparisonPreservesCaseSpacesAndUtf8Length()
    {
        var userId = Guid.NewGuid();
        var issuer = $"https://issuer.example.invalid/{Guid.NewGuid():N}";
        var subjects = new[] { "Subject", "subject", "Subject ", "Subject\0", "é", "é ", new string('x', 512) };
        await using (var context = fixture.CreateContext())
        {
            context.Add(new User { Id = userId, Status = "active", Email = $"{userId:N}@example.invalid", NormalizedEmail = $"{userId:N}@example.invalid".ToUpperInvariant() });
            foreach (var subject in subjects)
            {
                context.Add(new ExternalIdentity { Id = Guid.NewGuid(), UserId = userId, Issuer = issuer, Subject = subject });
            }

            await context.SaveChangesAsync();
        }

        foreach (var subject in subjects)
        {
            await using var context = fixture.CreateContext();
            var identity = await context.Set<ExternalIdentity>().AsNoTracking()
                .SingleAsync(x => x.Issuer == issuer && x.Subject == subject);
            Assert.Equal(subject, identity.Subject);
        }

        await using (var context = fixture.CreateContext())
        {
            context.Add(new ExternalIdentity { Id = Guid.NewGuid(), UserId = userId, Issuer = issuer, Subject = "Subject" });
            var error = await Assert.ThrowsAsync<DbUpdateException>(() => context.SaveChangesAsync());
            Assert.Contains(Assert.IsType<SqlException>(error.InnerException).Number, DuplicateKeyErrorNumbers);
        }
    }

    /// <summary>Preserves ordinal distinctions for provider event receipts and idempotency keys.</summary>
    /// <returns>A task representing the asynchronous operation.</returns>
    [Fact]
    public async Task ProviderReceiptsAndIdempotencyKeysRetainOrdinalComparisons()
    {
        var issuer = $"https://issuer.example.invalid/{Guid.NewGuid():N}";
        var principal = Guid.NewGuid().ToByteArray().Concat(Guid.NewGuid().ToByteArray()).ToArray();
        await using (var context = fixture.CreateContext())
        {
            foreach (var eventId in new[] { "event", "event ", "Event" })
            {
                context.Add(new ProviderEventReceipt { Issuer = issuer, EventId = eventId, ReceivedAt = DateTimeOffset.UtcNow });
            }

            foreach (var key in new[] { "key", "Key", new string('k', 128) })
            {
                context.Add(new IdempotencyRecord
                {
                    Id = Guid.NewGuid(),
                    PrincipalHash = principal,
                    Operation = "operation",
                    Key = key,
                    RequestHash = new byte[32],
                    ResponseJson = "{}",
                    ExpiresAt = DateTimeOffset.UtcNow.AddDays(1)
                });
            }

            await context.SaveChangesAsync();
        }

        await using var db = fixture.CreateContext();
        Assert.Equal(3, await db.Set<ProviderEventReceipt>().CountAsync(x => x.Issuer == issuer));
        Assert.Equal("event ", (await db.Set<ProviderEventReceipt>().SingleAsync(x => x.Issuer == issuer && x.EventId == "event ")).EventId);
        Assert.Equal("Key", (await db.Set<IdempotencyRecord>().SingleAsync(x => x.PrincipalHash == principal && x.Key == "Key")).Key);
    }
}

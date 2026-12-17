using Identity.Application.Features.Onboarding;
using Identity.Application.Identity;
using Identity.Application.ProviderLogs;
using Identity.Auth0;
using Identity.Infrastructure.Persistence.Database;
using Identity.Infrastructure.Persistence.Entities;
using Identity.Infrastructure.Persistence.Onboarding;
using Identity.Infrastructure.Persistence.ProviderLogs;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace Identity.IntegrationTests.ProviderLogs;

/// <summary>Integration tests for persisted provider-log checkpoints, receipts, and audits.</summary>
/// <param name="fixture">The shared database fixture used by the tests.</param>
[Collection(DatabaseCollection.Name)]
public sealed class DatabaseProviderLogTests(DatabaseFixture fixture)
{
    /// <summary>Fences concurrent page commits and deduplicates receipts and login audit records.</summary>
    /// <returns>A task representing the asynchronous operation.</returns>
    [Fact]
    public async Task CheckpointsFenceConcurrentPagesAndDeduplicateReceiptsAndAudit()
    {
        var issuer = $"https://issuer-{Guid.NewGuid():N}.example.invalid/";
        string Url(string id) => $"{issuer}api/v2/logs?from={id}&take=100";
        var profile = new IdentityProfile(issuer, Guid.NewGuid().ToString(), $"{Guid.NewGuid():N}@example.invalid", true, "User");
        await using var db = fixture.CreateContext();
        var owner = await new OnboardingStore(db, TimeProvider.System).CreateAsync(profile, "Owner", "onboarding", "test", CancellationToken.None);
        db.ChangeTracker.Clear();
        var store = new ProviderLogStore(db, TimeProvider.System, new Auth0ProviderLogUrlValidator());
        var initial = await store.GetOrCreateAsync(issuer, Url("start"), CancellationToken.None);
        Assert.Equal(initial, await store.GetOrCreateAsync(issuer, Url("ignored"), CancellationToken.None));
        var login = new ProviderLogEvent("one", ProviderLogEventKind.LoginSucceeded, profile.Subject, DateTimeOffset.UtcNow);
        var page = new ProviderLogPage(Url("next"), [login, new("two", ProviderLogEventKind.LoginFailed, "unknown", DateTimeOffset.UtcNow), new("three", ProviderLogEventKind.Other, null, DateTimeOffset.UtcNow), login]);
        await using var otherDb = fixture.CreateContext();
        var results = await Task.WhenAll(store.CommitAsync(issuer, initial, page, CancellationToken.None),
            new ProviderLogStore(otherDb, TimeProvider.System, new Auth0ProviderLogUrlValidator()).CommitAsync(issuer, initial, page, CancellationToken.None));
        Assert.Single(results, x => x);
        Assert.Equal(3, await db.Set<ProviderEventReceipt>().CountAsync(x => x.Issuer == issuer));
        var audit = await db.Set<AuditRecord>().AsNoTracking().Where(x => x.ActorType == "provider" && x.ActorId == issuer).ToArrayAsync();
        Assert.Equal(2, audit.Length);
        Assert.Contains(audit, x => x.Action == "provider.login.succeeded" && x.SubjectUserId == owner.UserId);
        Assert.Contains(audit, x => x.Action == "provider.login.failed" && x.SubjectUserId == null);
        var current = await store.GetOrCreateAsync(issuer, Url("start"), CancellationToken.None);
        Assert.Equal(1, current.Version);
        Assert.False(await store.CommitAsync(issuer, initial, page, CancellationToken.None));
        Assert.True(await store.CommitAsync(issuer, current, new ProviderLogPage(Url("later"), [login]), CancellationToken.None));
        Assert.Equal(2, await db.Set<AuditRecord>().CountAsync(x => x.ActorType == "provider" && x.ActorId == issuer));
        var checkpoint = await store.GetOrCreateAsync(issuer, Url("start"), CancellationToken.None);
        await Assert.ThrowsAsync<ArgumentException>(() => store.CommitAsync(issuer, checkpoint, new ProviderLogPage(Url("later"), [login]), CancellationToken.None));
        Assert.Equal(checkpoint, await store.GetOrCreateAsync(issuer, Url("start"), CancellationToken.None));
    }
}

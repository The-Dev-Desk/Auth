using System.Data;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Identity.Application.Features.Onboarding;
using Identity.Application.Identity;
using Identity.Application.ProviderLogs;
using Identity.Auth0;
using Identity.Infrastructure.Persistence;
using Identity.Infrastructure.Persistence.Database;
using Identity.Infrastructure.Persistence.Onboarding;
using Identity.Infrastructure.Persistence.ProviderLogs;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Identity.IntegrationTests.ProviderLogs;

/// <summary>Integration tests for provider-log storage, validation, replay, and reconciliation.</summary>
/// <param name="fixture">The shared database fixture used to create contexts.</param>
public sealed class ProviderLogStoreTests(DatabaseFixture fixture) : IClassFixture<DatabaseFixture>
{
    private const string Issuer = "https://identity.example.invalid/";
    private static string Url(string id) => $"{Issuer}api/v2/logs?from={id}&take=100";

    /// <summary>Requires provider-log registration to supply an explicit URL validator.</summary>
    /// <returns>A task representing the asynchronous operation.</returns>
    [Fact]
    public async Task ProviderLogRegistrationRequiresAnExplicitValidator()
    {
        var services = new ServiceCollection();
        services.AddSingleton(TimeProvider.System);
        services.AddProviderLogDatabase(fixture.ConnectionString);
        using (var missing = services.BuildServiceProvider())
        using (var scope = missing.CreateScope())
            Assert.Throws<InvalidOperationException>(() => scope.ServiceProvider.GetRequiredService<IProviderLogStore>());

        var validator = new RecordingValidator();
        services.AddSingleton<IProviderLogUrlValidator>(validator);
        using var provider = services.BuildServiceProvider();
        using var validScope = provider.CreateScope();
        Assert.Same(validator, validScope.ServiceProvider.GetRequiredService<IProviderLogUrlValidator>());
        validator.RejectedUrl = Url("start");
        var store = validScope.ServiceProvider.GetRequiredService<IProviderLogStore>();
        await Assert.ThrowsAsync<ArgumentException>(() => store.GetOrCreateAsync(Issuer, Url("start"), CancellationToken.None));
        Assert.Equal(new[] { Url("start") }, validator.ValidatedUrls);
    }

    /// <summary>Uses the injected validator for initial, persisted, and committed checkpoint URLs.</summary>
    /// <returns>A task representing the asynchronous operation.</returns>
    [Fact]
    public async Task StoreUsesInjectedValidatorForInitialStoredAndCommittedUrls()
    {
        var issuer = $"https://validator-{Guid.NewGuid():N}.example.invalid/";
        var initialUrl = issuer + "api/v2/logs?from=start&take=100";
        var nextUrl = issuer + "api/v2/logs?from=next&take=100";
        var validator = new RecordingValidator();
        await using var db = Context();
        Assert.Throws<ArgumentNullException>(() => new ProviderLogStore(db, TimeProvider.System, null!));
        var store = new ProviderLogStore(db, TimeProvider.System, validator);
        var checkpoint = await store.GetOrCreateAsync(issuer, initialUrl, CancellationToken.None);
        Assert.Equal(new[] { initialUrl, initialUrl }, validator.ValidatedUrls);

        validator.ValidatedUrls.Clear();
        validator.RejectedUrl = nextUrl;
        var page = new ProviderLogPage(nextUrl, [new ProviderLogEvent("one", ProviderLogEventKind.LoginSucceeded, null, DateTimeOffset.UtcNow)]);
        await Assert.ThrowsAsync<ArgumentException>(() => store.CommitAsync(issuer, checkpoint, page, CancellationToken.None));
        Assert.Equal(new[] { initialUrl, nextUrl }, validator.ValidatedUrls);
        Assert.False(await db.ProviderEventReceipts.AnyAsync(x => x.Issuer == issuer));
        Assert.False(await db.AuditRecords.AnyAsync(x => x.ActorId == issuer && x.ActorType == "provider"));

        validator.RejectedUrl = null;
        Assert.Equal(checkpoint, await store.GetOrCreateAsync(issuer, initialUrl, CancellationToken.None));
        validator.ValidatedUrls.Clear();
        Assert.True(await store.CommitAsync(issuer, checkpoint, page, CancellationToken.None));
        Assert.Equal(new[] { initialUrl, nextUrl }, validator.ValidatedUrls);
        Assert.Equal((initialUrl, nextUrl), Assert.Single(validator.ComparedUrls));
    }

    /// <summary>Sanitizes invalid persisted checkpoints and recovers them from a known receipt through operator replay.</summary>
    /// <returns>A task representing the asynchronous operation.</returns>
    [Fact]
    public async Task InvalidPersistedCheckpointIsSanitizedAndCanBeReplayedFromKnownReceipt()
    {
        const string issuer = "https://invalid-checkpoint.example.invalid/";
        var initialUrl = issuer + "api/v2/logs?from=start&take=100";
        var unsafeUrl = issuer + "api/v2/logs?from=next&take=100&q=private-filter";
        await using var db = Context();
        var store = new ProviderLogStore(db, TimeProvider.System, new Auth0ProviderLogUrlValidator());
        var initial = await store.GetOrCreateAsync(issuer, initialUrl, CancellationToken.None);
        Assert.True(await store.CommitAsync(issuer, initial, new ProviderLogPage(issuer + "api/v2/logs?from=next&take=100",
            [new ProviderLogEvent("known", ProviderLogEventKind.LoginSucceeded, null, DateTimeOffset.UtcNow)]), CancellationToken.None));
        Assert.Equal(1, await db.ProviderCheckpoints.Where(x => x.Issuer == issuer)
            .ExecuteUpdateAsync(set => set.SetProperty(x => x.NextUrl, unsafeUrl)));
        var error = await Assert.ThrowsAsync<ProviderLogCheckpointException>(() => store.GetOrCreateAsync(issuer, initialUrl, CancellationToken.None));
        Assert.DoesNotContain("private-filter", error.ToString());
        Assert.DoesNotContain(issuer, error.ToString());
        var persisted = await db.ProviderCheckpoints.AsNoTracking().SingleAsync(x => x.Issuer == issuer);
        Assert.Equal(unsafeUrl, persisted.NextUrl);
        Assert.Equal(1, persisted.Version);
        Assert.Equal(1, await db.ProviderEventReceipts.CountAsync(x => x.Issuer == issuer));
        Assert.Equal(1, await db.AuditRecords.CountAsync(x => x.ActorId == issuer && x.ActorType == "provider"));
        await using var connection = new SqlConnection(fixture.ConnectionString);
        await connection.OpenAsync();
        await using var replay = new SqlCommand("EXEC dbo.usp_ReplayProviderLogs @Issuer=@issuer, @EventId='known', @ExpectedVersion=@version, @Reason='reconcile checkpoint'", connection);
        replay.Parameters.AddWithValue("issuer", issuer);
        replay.Parameters.AddWithValue("version", persisted.Version);
        Assert.True((bool)(await replay.ExecuteScalarAsync())!);
        var recovered = await store.GetOrCreateAsync(issuer, initialUrl, CancellationToken.None);
        Assert.Equal(issuer + "api/v2/logs?from=known&take=100", recovered.NextUrl);
        Assert.Equal(2, recovered.Version);
        await Assert.ThrowsAsync<ArgumentException>(() => store.GetOrCreateAsync(issuer, issuer + "api/v2/logs?from=start&take=100&q=invalid", CancellationToken.None));
    }

    /// <summary>Rejects filtered, nonadvancing, or invalid-event pages without persisting checkpoint or receipt changes.</summary>
    /// <returns>A task representing the asynchronous operation.</returns>
    [Fact]
    public async Task RejectsFilteredOrNonAdvancingPagesWithoutChangingCheckpointOrReceipts()
    {
        const string issuer = "https://invalid-page.example.invalid/";
        await using var db = Context();
        var store = new ProviderLogStore(db, TimeProvider.System, new Auth0ProviderLogUrlValidator());
        var initial = await store.GetOrCreateAsync(issuer, issuer + "api/v2/logs?from=start&take=100", CancellationToken.None);
        var entry = new ProviderLogEvent("event", ProviderLogEventKind.LoginSucceeded, null, DateTimeOffset.UtcNow);
        foreach (var next in new[]
        {
            issuer + "api/v2/logs?take=50&from=%73tart",
            issuer + "api/v2/logs?from=next&take=100&q=type%3As"
        })
        {
            await Assert.ThrowsAsync<ArgumentException>(() => store.CommitAsync(issuer, initial, new ProviderLogPage(next, [entry]), CancellationToken.None));
            Assert.Equal(initial, await store.GetOrCreateAsync(issuer, issuer + "api/v2/logs?from=start&take=100", CancellationToken.None));
            Assert.False(await db.ProviderEventReceipts.AnyAsync(x => x.Issuer == issuer));
            Assert.False(await db.AuditRecords.AnyAsync(x => x.ActorId == issuer && x.ActorType == "provider"));
        }
        var invalidKind = new ProviderLogEvent("invalid", (ProviderLogEventKind)int.MaxValue, null, DateTimeOffset.UtcNow);
        await Assert.ThrowsAsync<ArgumentException>(() => store.CommitAsync(issuer, initial,
            new ProviderLogPage(issuer + "api/v2/logs?from=next&take=100", [invalidKind]), CancellationToken.None));
        Assert.Equal(initial, await store.GetOrCreateAsync(issuer, issuer + "api/v2/logs?from=start&take=100", CancellationToken.None));
        Assert.False(await db.ProviderEventReceipts.AnyAsync(x => x.Issuer == issuer));
    }

    /// <summary>Commits checkpoint, receipts, and login audits atomically while rejecting stale pages.</summary>
    /// <returns>A task representing the asynchronous operation.</returns>
    [Fact]
    public async Task CheckpointReceiptsAndLoginAuditCommitAtomicallyAndFenceStalePages()
    {
        var profile = new IdentityProfile(Issuer, Guid.NewGuid().ToString(), $"{Guid.NewGuid():N}@example.invalid", true, "Owner");
        await using var db = Context();
        var owner = await new OnboardingStore(db, TimeProvider.System).CreateAsync(profile, "Owner", "provider-logs", "test", CancellationToken.None);
        var store = new ProviderLogStore(db, TimeProvider.System, new Auth0ProviderLogUrlValidator());
        var initial = await store.GetOrCreateAsync(Issuer, Url("start"), CancellationToken.None);
        Assert.Equal(0, initial.Version);
        Assert.Equal(initial, await store.GetOrCreateAsync(Issuer, Url("different"), CancellationToken.None));
        var timestamp = DateTimeOffset.UtcNow.AddMinutes(-1);
        var login = new ProviderLogEvent("one", ProviderLogEventKind.LoginSucceeded, profile.Subject, timestamp);
        var page = new ProviderLogPage(Url("next"), [login, new("two", ProviderLogEventKind.LoginFailed, "unknown-subject", timestamp),
            new("three", ProviderLogEventKind.Other, null, timestamp), login]);
        await using var otherDb = Context();
        var outcomes = await Task.WhenAll(store.CommitAsync(Issuer, initial, page, CancellationToken.None),
            new ProviderLogStore(otherDb, TimeProvider.System, new Auth0ProviderLogUrlValidator()).CommitAsync(Issuer, initial, page, CancellationToken.None));
        Assert.Single(outcomes, x => x);
        Assert.Equal(3, await db.ProviderEventReceipts.CountAsync(x => x.Issuer == Issuer));
        var audit = await db.AuditRecords.AsNoTracking().Where(x => x.ActorType == "provider" && x.ActorId == Issuer).ToArrayAsync();
        Assert.Equal(2, audit.Length);
        Assert.Contains(audit, x => x.Action == "provider.login.succeeded" && x.SubjectUserId == owner.UserId);
        Assert.Contains(audit, x => x.Action == "provider.login.failed" && x.SubjectUserId == null);
        Assert.All(audit, x => Assert.DoesNotContain(profile.Subject, x.TargetId));
        var current = await store.GetOrCreateAsync(Issuer, Url("start"), CancellationToken.None);
        Assert.Equal(1, current.Version);
        Assert.Equal(Url("next"), current.NextUrl);
        Assert.False(await store.CommitAsync(Issuer, initial, page, CancellationToken.None));
        Assert.True(await store.CommitAsync(Issuer, current, new ProviderLogPage(Url("later"), [login]), CancellationToken.None));
        Assert.Equal(2, await db.AuditRecords.CountAsync(x => x.ActorType == "provider" && x.ActorId == Issuer));
        var beforeFailure = await store.GetOrCreateAsync(Issuer, Url("start"), CancellationToken.None);
        await using var connection = new SqlConnection(fixture.ConnectionString);
        await connection.OpenAsync();
        await using (var setup = new SqlCommand("ALTER TABLE AuditRecords WITH NOCHECK ADD CONSTRAINT test_reject_provider_login CHECK (Action <> 'provider.login.succeeded')", connection))
            await setup.ExecuteNonQueryAsync();
        try
        {
            var failedPage = new ProviderLogPage(Url("failure"), [new("four", ProviderLogEventKind.LoginSucceeded, profile.Subject, timestamp)]);
            await Assert.ThrowsAsync<DbUpdateException>(() => store.CommitAsync(Issuer, beforeFailure, failedPage, CancellationToken.None));
            Assert.False(await db.ProviderEventReceipts.AnyAsync(x => x.Issuer == Issuer && x.EventId == "four"));
            Assert.Equal(beforeFailure, await store.GetOrCreateAsync(Issuer, Url("start"), CancellationToken.None));
        }
        finally
        {
            await using var cleanup = new SqlCommand("ALTER TABLE AuditRecords DROP CONSTRAINT test_reject_provider_login", connection);
            await cleanup.ExecuteNonQueryAsync();
        }
    }

    /// <summary>Preserves ordinal identity matching and issuer isolation across batched lookups and duplicate events.</summary>
    /// <returns>A task representing the asynchronous operation.</returns>
    [Fact]
    public async Task BatchedLookupsPreserveOrdinalIdentifiersIssuerIsolationAndFirstDuplicate()
    {
        var issuer = $"https://batch-{Guid.NewGuid():N}.example.invalid/";
        var otherIssuer = $"https://batch-other-{Guid.NewGuid():N}.example.invalid/";
        string url(string cursor) => $"{issuer}api/v2/logs?from={cursor}&take=100";
        await using var db = Context();
        var onboarding = new OnboardingStore(db, TimeProvider.System);
        async Task<Guid> CreateUser(string identityIssuer, string subject)
        {
            var unique = Guid.NewGuid().ToString("N");
            var profile = new IdentityProfile(identityIssuer, subject, $"{unique}@example.invalid", true, "Owner");
            return (await onboarding.CreateAsync(profile, "Owner", unique, unique, CancellationToken.None)).UserId;
        }

        var lowerUser = await CreateUser(issuer, "user");
        var upperUser = await CreateUser(issuer, "User");
        var spacedUser = await CreateUser(issuer, "user ");
        var replacementUser = await CreateUser(issuer, "user-\uD800");
        await CreateUser(otherIssuer, "foreign");
        var store = new ProviderLogStore(db, TimeProvider.System, new Auth0ProviderLogUrlValidator());
        var initial = await store.GetOrCreateAsync(issuer, url("start"), CancellationToken.None);
        var now = DateTimeOffset.UtcNow;
        Assert.True(await store.CommitAsync(issuer, initial,
            new ProviderLogPage(url("first"), [new("event", ProviderLogEventKind.LoginSucceeded, "user", now),
                new("invalid-\uD800", ProviderLogEventKind.Other, null, now)]), CancellationToken.None));
        var checkpoint = await store.GetOrCreateAsync(issuer, url("start"), CancellationToken.None);
        Assert.True(await store.CommitAsync(issuer, checkpoint, new ProviderLogPage(url("second"),
        [
            new("event", ProviderLogEventKind.LoginFailed, "User", now),
            new("Event", ProviderLogEventKind.LoginSucceeded, "User", now),
            new("Event", ProviderLogEventKind.LoginFailed, "user", now),
            new("event ", ProviderLogEventKind.LoginFailed, "user ", now),
            new("foreign", ProviderLogEventKind.LoginSucceeded, "foreign", now),
            new("lower", ProviderLogEventKind.LoginSucceeded, "user", now),
            new("invalid-\uD800", ProviderLogEventKind.LoginSucceeded, "user", now),
            new("replacement", ProviderLogEventKind.LoginSucceeded, "user-\uD800", now),
            new("ignored", ProviderLogEventKind.Other, "user", now),
            new("ignored", ProviderLogEventKind.LoginSucceeded, "user", now)
        ]), CancellationToken.None));

        Assert.Equal(8, await db.ProviderEventReceipts.CountAsync(x => x.Issuer == issuer));
        var audit = await db.AuditRecords.AsNoTracking().Where(x => x.ActorType == "provider" && x.ActorId == issuer).ToArrayAsync();
        Assert.Equal(6, audit.Length);
        void Check(string id, string action, Guid? user)
        {
            var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes($"{issuer}\n{id}")));
            var record = Assert.Single(audit, x => x.TargetId == hash);
            Assert.Equal(action, record.Action);
            Assert.Equal(user, record.SubjectUserId);
        }
        Check("event", "provider.login.succeeded", lowerUser);
        Check("Event", "provider.login.succeeded", upperUser);
        Check("event ", "provider.login.failed", spacedUser);
        Check("foreign", "provider.login.succeeded", null);
        Check("lower", "provider.login.succeeded", lowerUser);
        Check("replacement", "provider.login.succeeded", replacementUser);
    }

    /// <summary>Requires a known replay anchor, fences stale workers, and records replay audits without duplicates.</summary>
    /// <returns>A task representing the asynchronous operation.</returns>
    [Fact]
    public async Task OperatorReplayRequiresKnownAnchorAndVersionFencesWorkersWithoutDuplicatingAudits()
    {
        const string issuer = "https://replay.example.invalid/";
        string url(string id) => $"{issuer}api/v2/logs?from={id}&take=100";
        await using var db = Context();
        var store = new ProviderLogStore(db, TimeProvider.System, new Auth0ProviderLogUrlValidator());
        var first = await store.GetOrCreateAsync(issuer, url("start"), CancellationToken.None);
        var login = new ProviderLogEvent("known", ProviderLogEventKind.LoginSucceeded, null, DateTimeOffset.UtcNow);
        Assert.True(await store.CommitAsync(issuer, first, new ProviderLogPage(url("later"), [login]), CancellationToken.None));
        var current = await store.GetOrCreateAsync(issuer, url("start"), CancellationToken.None);
        await using var connection = new SqlConnection(fixture.ConnectionString);
        await connection.OpenAsync();
        async Task<bool> Replay(SqlConnection target, string eventId, long version, string reason)
        {
            await using var command = new SqlCommand("EXEC dbo.usp_ReplayProviderLogs @Issuer=@issuer, @EventId=@event, @ExpectedVersion=@version, @Reason=@reason", target);
            command.Parameters.AddWithValue("issuer", issuer);
            command.Parameters.AddWithValue("event", eventId);
            command.Parameters.AddWithValue("version", version);
            command.Parameters.AddWithValue("reason", reason);
            return (bool)(await command.ExecuteScalarAsync())!;
        }
        Assert.False(await Replay(connection, "unknown", current.Version, "unknown anchor"));
        Assert.False(await Replay(connection, "known", current.Version - 1, "stale version"));
        Assert.False(await Replay(connection, new string('a', 256), current.Version, "maximum length anchor"));
        var invalid = await Assert.ThrowsAsync<SqlException>(() => Replay(connection, "known&take=1", current.Version, "invalid"));
        Assert.Equal(51021, invalid.Number);
        await Assert.ThrowsAsync<SqlException>(() => Replay(connection, new string('a', 257), current.Version, "too long"));
        await Assert.ThrowsAsync<SqlException>(() => Replay(connection, "known", current.Version, " "));
        await using (var setup = new SqlCommand("ALTER TABLE dbo.AuditRecords WITH NOCHECK ADD CONSTRAINT test_reject_provider_replay CHECK (Action <> 'provider.logs.replay_requested')", connection))
            await setup.ExecuteNonQueryAsync();
        try
        {
            await Assert.ThrowsAsync<SqlException>(() => Replay(connection, "known", current.Version, "audit must succeed"));
            Assert.Equal(current, await store.GetOrCreateAsync(issuer, url("start"), CancellationToken.None));
        }
        finally
        {
            await using var cleanup = new SqlCommand("ALTER TABLE dbo.AuditRecords DROP CONSTRAINT test_reject_provider_replay", connection);
            await cleanup.ExecuteNonQueryAsync();
        }
        await using (var begin = new SqlCommand("BEGIN TRANSACTION", connection))
        {
            await begin.ExecuteNonQueryAsync();
            Assert.True(await Replay(connection, "known", current.Version, "rolled back"));
            await using var rollback = new SqlCommand("ROLLBACK TRANSACTION", connection);
            await rollback.ExecuteNonQueryAsync();
        }
        Assert.Equal(current, await store.GetOrCreateAsync(issuer, url("start"), CancellationToken.None));
        await using var other = new SqlConnection(fixture.ConnectionString);
        await other.OpenAsync();
        var outcomes = await Task.WhenAll(Replay(connection, "known", current.Version, "reconcile"),
            Replay(other, "known", current.Version, "concurrent reconciliation"));
        Assert.Single(outcomes, x => x);
        var rewound = await store.GetOrCreateAsync(issuer, url("start"), CancellationToken.None);
        Assert.Equal(current.Version + 1, rewound.Version);
        Assert.Equal(current.UpdatedAt, rewound.UpdatedAt);
        Assert.Equal(url("known"), rewound.NextUrl);
        Assert.False(await store.CommitAsync(issuer, current, new ProviderLogPage(url("stale"), [login]), CancellationToken.None));
        Assert.True(await store.CommitAsync(issuer, rewound, new ProviderLogPage(url("later"), [login]), CancellationToken.None));
        Assert.Equal(1, await db.ProviderEventReceipts.CountAsync(x => x.Issuer == issuer));
        Assert.Equal(1, await db.AuditRecords.CountAsync(x => x.ActorType == "provider" && x.ActorId == issuer));
        var target = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(issuer)));
        var audit = await db.AuditRecords.AsNoTracking().Where(x => x.Action == "provider.logs.replay_requested" && x.TargetId == target).ToArrayAsync();
        Assert.Equal(5, audit.Length);
        Assert.Single(audit, x => JsonDocument.Parse(x.AfterJson!).RootElement.GetProperty("replayed").GetBoolean());
        Assert.All(audit, x =>
        {
            Assert.Equal("operator", x.ActorType);
            Assert.DoesNotContain("known", x.TargetId);
            Assert.DoesNotContain("known", x.AfterJson!);
            Assert.DoesNotContain(issuer, x.TargetId);
        });
    }

    /// <summary>Counts distinct receipts only for the selected issuer and audits reconciliation reads.</summary>
    /// <returns>A task representing the asynchronous operation.</returns>
    [Fact]
    public async Task ReconciliationCountsOnlyDistinctReceiptsForTheSpecifiedIssuerAndAuditsTheRead()
    {
        const string issuer = "https://reconcile.example.invalid/";
        const string otherIssuer = "https://other.example.invalid/";
        await using var db = Context();
        var store = new ProviderLogStore(db, TimeProvider.System, new Auth0ProviderLogUrlValidator());
        foreach (var (source, id) in new[] { (issuer, "known"), (otherIssuer, "other-only") })
        {
            var checkpoint = await store.GetOrCreateAsync(source, source + "api/v2/logs?from=start&take=100", CancellationToken.None);
            Assert.True(await store.CommitAsync(source, checkpoint, new ProviderLogPage(source + "api/v2/logs?from=next&take=100",
                [new ProviderLogEvent(id, ProviderLogEventKind.Other, null, DateTimeOffset.UtcNow)]), CancellationToken.None));
        }
        await using var connection = new SqlConnection(fixture.ConnectionString);
        await connection.OpenAsync();
        async Task<(int Provided, int Matched)> Reconcile(string[] ids, string reason)
        {
            await using var command = new SqlCommand("dbo.usp_ReconcileProviderReceipts", connection) { CommandType = CommandType.StoredProcedure };
            command.Parameters.AddWithValue("issuer", issuer);
            using var events = new DataTable();
            events.Columns.Add("EventId", typeof(string));
            foreach (var id in ids) events.Rows.Add(id);
            command.Parameters.Add(new SqlParameter("@Events", SqlDbType.Structured) { TypeName = "dbo.ProviderEventIds", Value = events });
            command.Parameters.AddWithValue("reason", reason);
            await using var reader = await command.ExecuteReaderAsync();
            Assert.True(await reader.ReadAsync());
            var result = (reader.GetInt32(0), reader.GetInt32(1));
            Assert.False(await reader.ReadAsync());
            return result;
        }
        Assert.Equal((3, 1), await Reconcile(["known", "other-only", "missing"], "compare provider page"));
        Assert.Equal((1, 0), await Reconcile([new string('a', 256)], "maximum length"));
        foreach (var ids in new[] { [], ["known", "known"], [""], [new string('a', 257)], Enumerable.Repeat("x", 101).ToArray() })
        {
            await Assert.ThrowsAsync<SqlException>(() => Reconcile(ids, "invalid"));
        }
        await Assert.ThrowsAsync<SqlException>(() => Reconcile(["known"], " "));
        await using (var setup = new SqlCommand("ALTER TABLE dbo.AuditRecords WITH NOCHECK ADD CONSTRAINT test_reject_provider_reconcile CHECK (Action <> 'provider.logs.reconciled')", connection))
            await setup.ExecuteNonQueryAsync();
        try
        {
            await Assert.ThrowsAsync<SqlException>(() => Reconcile(["known"], "audit must succeed"));
        }
        finally
        {
            await using var cleanup = new SqlCommand("ALTER TABLE dbo.AuditRecords DROP CONSTRAINT test_reject_provider_reconcile", connection);
            await cleanup.ExecuteNonQueryAsync();
        }
        await using (var begin = new SqlCommand("BEGIN TRANSACTION", connection))
        {
            await begin.ExecuteNonQueryAsync();
            Assert.Equal((1, 1), await Reconcile(["known"], "rolled back"));
            await using var rollback = new SqlCommand("ROLLBACK TRANSACTION", connection);
            await rollback.ExecuteNonQueryAsync();
        }
        var audit = await db.AuditRecords.AsNoTracking().Where(x => x.Action == "provider.logs.reconciled").ToArrayAsync();
        Assert.Equal(2, audit.Length);
        Assert.Contains(audit, x => JsonDocument.Parse(x.AfterJson!).RootElement.GetProperty("provided").GetInt32() == 3 && JsonDocument.Parse(x.AfterJson!).RootElement.GetProperty("matched").GetInt32() == 1);
        Assert.All(audit, x =>
        {
            Assert.Equal("operator", x.ActorType);
            Assert.DoesNotContain(issuer, x.TargetId);
            Assert.DoesNotContain("known", x.AfterJson!);
            Assert.DoesNotContain("other-only", x.AfterJson!);
        });
    }

    /// <summary>Creates a database context from the shared integration-test fixture.</summary>
    /// <returns>A new database context for a provider-log test.</returns>
    private IdentityDbContext Context() => fixture.CreateContext();

    private sealed class RecordingValidator : IProviderLogUrlValidator
    {
        private readonly Auth0ProviderLogUrlValidator inner = new();
        /// <summary>Gets the URLs passed to <see cref="Validate"/>.</summary>
        public List<string> ValidatedUrls { get; } = [];
        /// <summary>Gets the URL pairs passed to <see cref="SamePosition"/>.</summary>
        public List<(string First, string Second)> ComparedUrls { get; } = [];
        /// <summary>Gets or sets the URL that the test validator should reject.</summary>
        public string? RejectedUrl { get; set; }

        /// <summary>Records and validates a provider-log URL, optionally rejecting a configured URL.</summary>
        /// <param name="issuer">The expected issuer for the URL.</param>
        /// <param name="url">The URL to validate.</param>
        /// <returns>The parsed and validated URL.</returns>
        public Uri Validate(string issuer, string url)
        {
            ValidatedUrls.Add(url);
            if (url == RejectedUrl) throw new ArgumentException("Rejected by the configured validator.", nameof(url));
            return inner.Validate(issuer, url);
        }

        /// <summary>Records a pair of provider-log URLs and compares their cursor positions.</summary>
        /// <param name="issuer">The expected issuer for both URLs.</param>
        /// <param name="firstUrl">The first validated URL.</param>
        /// <param name="secondUrl">The second validated URL.</param>
        /// <returns><see langword="true"/> when both URLs identify the same position.</returns>
        public bool SamePosition(string issuer, string firstUrl, string secondUrl)
        {
            ComparedUrls.Add((firstUrl, secondUrl));
            return inner.SamePosition(issuer, firstUrl, secondUrl);
        }
    }
}

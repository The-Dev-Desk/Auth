using System.Data;
using Identity.Application.ProviderLogs;
using Identity.Auth0;
using Identity.Infrastructure.Persistence.Database;
using Identity.Infrastructure.Persistence.Entities;
using Identity.Infrastructure.Persistence.ProviderLogs;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace Identity.IntegrationTests.Operations;

/// <summary>Integration tests for operator reconciliation and provider-log replay procedures.</summary>
/// <param name="fixture">The shared database fixture used by the tests.</param>
[Collection(DatabaseCollection.Name)]
public sealed class DatabaseOperatorTests(DatabaseFixture fixture)
{
    /// <summary>Audits reconciliation and replay, rewinds checkpoints, and rejects stale provider pages.</summary>
    /// <returns>A task representing the asynchronous operation.</returns>
    [Fact]
    public async Task ReconciliationAndReplayAreAuditedAndFenceStalePages()
    {
        var issuer = $"https://issuer-{Guid.NewGuid():N}.example.invalid/";
        string Url(string id) => $"{issuer}api/v2/logs?from={id}&take=100";
        await using var db = fixture.CreateContext();
        var store = new ProviderLogStore(db, TimeProvider.System, new Auth0ProviderLogUrlValidator());
        var initial = await store.GetOrCreateAsync(issuer, Url("start"), CancellationToken.None);
        var page = new ProviderLogPage(Url("next"), [new("known", ProviderLogEventKind.LoginSucceeded, null, DateTimeOffset.UtcNow), new("event ", ProviderLogEventKind.Other, null, DateTimeOffset.UtcNow)]);
        Assert.True(await store.CommitAsync(issuer, initial, page, CancellationToken.None));
        var current = await store.GetOrCreateAsync(issuer, Url("start"), CancellationToken.None);
        await using var connection = new SqlConnection(fixture.ConnectionString);
        await connection.OpenAsync();

        async Task<(int Provided, int Matched)> Reconcile(params string[] ids)
        {
            using var events = new DataTable();
            events.Columns.Add("EventId", typeof(string));
            foreach (var id in ids) events.Rows.Add(id);
            await using var command = new SqlCommand("dbo.usp_ReconcileProviderReceipts", connection) { CommandType = CommandType.StoredProcedure };
            command.Parameters.AddWithValue("@Issuer", issuer);
            command.Parameters.AddWithValue("@Reason", "review provider page");
            command.Parameters.Add(new SqlParameter("@Events", SqlDbType.Structured) { TypeName = "dbo.ProviderEventIds", Value = events });
            await using var reader = await command.ExecuteReaderAsync();
            Assert.True(await reader.ReadAsync());
            return (reader.GetInt32(0), reader.GetInt32(1));
        }
        async Task<bool> Replay(string eventId, long version)
        {
            await using var command = new SqlCommand("dbo.usp_ReplayProviderLogs", connection) { CommandType = CommandType.StoredProcedure };
            command.Parameters.AddWithValue("@Issuer", issuer);
            command.Parameters.AddWithValue("@EventId", eventId);
            command.Parameters.AddWithValue("@ExpectedVersion", version);
            command.Parameters.AddWithValue("@Reason", "reconcile interval");
            return (bool)(await command.ExecuteScalarAsync())!;
        }
        Assert.Equal((3, 2), await Reconcile("known", "event ", "event"));
        await Assert.ThrowsAsync<SqlException>(() => Reconcile("known", "known"));
        Assert.False(await Replay("missing", current.Version));
        Assert.False(await Replay("known", current.Version - 1));
        await Assert.ThrowsAsync<SqlException>(() => Replay("known&take=1", current.Version));
        Assert.True(await Replay("known", current.Version));
        var rewound = await store.GetOrCreateAsync(issuer, Url("start"), CancellationToken.None);
        Assert.Equal(Url("known"), rewound.NextUrl);
        Assert.Equal(current.Version + 1, rewound.Version);
        Assert.Equal(current.UpdatedAt, rewound.UpdatedAt);
        Assert.False(await store.CommitAsync(issuer, current, new ProviderLogPage(Url("stale"), page.Events), CancellationToken.None));
        Assert.True(await store.CommitAsync(issuer, rewound, page, CancellationToken.None));
        Assert.Equal(1, await db.Set<AuditRecord>().CountAsync(x => x.ActorType == "provider" && x.ActorId == issuer));
        var audits = await db.Set<AuditRecord>().Where(x => x.Action == "provider.logs.replay_requested" && x.CorrelationId == "operator-provider-replay").ToListAsync();
        Assert.True(audits.Count >= 3);
        Assert.All(audits, x => Assert.DoesNotContain(issuer, x.TargetId));
    }
}

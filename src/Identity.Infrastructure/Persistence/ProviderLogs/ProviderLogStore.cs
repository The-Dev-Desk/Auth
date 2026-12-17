using System.Data;
using System.Security.Cryptography;
using System.Text;
using Identity.Application.ProviderLogs;
using Identity.Infrastructure.Persistence.Database;
using Identity.Infrastructure.Persistence.Entities;
using Identity.Infrastructure.Persistence.Identifiers;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace Identity.Infrastructure.Persistence.ProviderLogs;

/// <summary>Persists provider checkpoints, deduplicated event receipts, and linked login audit records atomically.</summary>
/// <param name="db">The separately authorized provider-log database context.</param>
/// <param name="timeProvider">The clock used to timestamp receipt and checkpoint updates.</param>
/// <param name="urlValidator">The validator for trusted provider checkpoint URLs.</param>
internal sealed class ProviderLogStore(IdentityDbContext db, TimeProvider timeProvider, IProviderLogUrlValidator urlValidator) : IProviderLogStore
{
    private readonly IProviderLogUrlValidator urlValidator = urlValidator ?? throw new ArgumentNullException(nameof(urlValidator));

    /// <inheritdoc />
    public async Task<ProviderLogCheckpoint> GetOrCreateAsync(string issuer, string initialUrl, CancellationToken cancellationToken)
    {
        urlValidator.Validate(issuer, initialUrl);
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        await LockCheckpointAsync(issuer, cancellationToken);
        var checkpoint = await db.Set<ProviderCheckpoint>().AsNoTracking().SingleOrDefaultAsync(x => x.Issuer == issuer, cancellationToken);
        if (checkpoint is null)
        {
            checkpoint = new ProviderCheckpoint { Issuer = issuer, NextUrl = initialUrl, UpdatedAt = timeProvider.GetUtcNow(), Version = 0 };
            db.Add(checkpoint);
            await db.SaveChangesAsync(cancellationToken);
        }

        try
        {
            urlValidator.Validate(issuer, checkpoint.NextUrl);
        }
        catch (ArgumentException)
        {
            throw new ProviderLogCheckpointException();
        }

        await transaction.CommitAsync(cancellationToken);
        return new ProviderLogCheckpoint(checkpoint.NextUrl, checkpoint.Version, checkpoint.UpdatedAt);
    }

    /// <inheritdoc />
    public async Task<bool> CommitAsync(string issuer, ProviderLogCheckpoint checkpoint, ProviderLogPage page, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(checkpoint);
        ArgumentNullException.ThrowIfNull(page);
        ArgumentNullException.ThrowIfNull(page.Events);
        urlValidator.Validate(issuer, checkpoint.NextUrl);
        urlValidator.Validate(issuer, page.NextUrl);

        if (checkpoint.Version < 0 || page.Events.Count > 100 ||
            (page.Events.Count > 0 && urlValidator.SamePosition(issuer, checkpoint.NextUrl, page.NextUrl)))
            throw new ArgumentException("The provider log page or checkpoint is invalid.", nameof(page));

        foreach (var entry in page.Events)
        {
            if (entry is null || string.IsNullOrWhiteSpace(entry.Id) || Encoding.UTF8.GetByteCount(entry.Id) > 256 ||
                !Enum.IsDefined(entry.Kind) ||
                (entry.Subject is not null && (string.IsNullOrWhiteSpace(entry.Subject) || Encoding.UTF8.GetByteCount(entry.Subject) > 512)))
                throw new ArgumentException("The provider log page contains an invalid event.", nameof(page));
        }

        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        await LockCheckpointAsync(issuer, cancellationToken);
        var current = await db.Set<ProviderCheckpoint>().AsNoTracking().SingleOrDefaultAsync(x => x.Issuer == issuer, cancellationToken);

        if (current is null || current.Version != checkpoint.Version || current.NextUrl != checkpoint.NextUrl)
            return false;

        var receivedAt = timeProvider.GetUtcNow();
        var unique = page.Events.DistinctBy(entry => entry.Id, StringComparer.Ordinal).ToArray();
        var receipts = await ReadReceiptsAsync(issuer, [.. unique.Select(entry => entry.Id)], cancellationToken);
        var newEvents = unique.Where(entry => !receipts.Contains(BinaryKey(entry.Id))).ToArray();
        var subjects = newEvents.Where(entry => entry.Kind is ProviderLogEventKind.LoginSucceeded or ProviderLogEventKind.LoginFailed)
            .Select(entry => entry.Subject).OfType<string>().Distinct(StringComparer.Ordinal).ToArray();
        var users = await ReadUsersAsync(issuer, subjects, cancellationToken);

        foreach (var entry in newEvents)
        {
            db.Add(new ProviderEventReceipt { Issuer = issuer, EventId = entry.Id, ReceivedAt = receivedAt });
            var action = entry.Kind switch
            {
                ProviderLogEventKind.LoginSucceeded => "provider.login.succeeded",
                ProviderLogEventKind.LoginFailed => "provider.login.failed",
                ProviderLogEventKind.Other => null,
                _ => throw new InvalidOperationException("The provider event category is invalid.")
            };

            if (action is null)
                continue;

            Guid? subjectId = entry.Subject is not null && users.TryGetValue(BinaryKey(entry.Subject), out var userId) ? userId : null;

            var eventHash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes($"{issuer}\n{entry.Id}")));
            db.Add(new AuditRecord
            {
                Id = Guid.NewGuid(),
                ActorType = "provider",
                ActorId = issuer,
                SubjectUserId = subjectId,
                Action = action,
                TargetType = "provider_event",
                TargetId = eventHash,
                OccurredAt = entry.OccurredAt.ToUniversalTime(),
                CorrelationId = "provider-log"
            });
        }

        await db.SaveChangesAsync(cancellationToken);
        var updated = await db.Set<ProviderCheckpoint>().Where(x => x.Issuer == issuer && x.Version == checkpoint.Version)
            .ExecuteUpdateAsync(set => set.SetProperty(x => x.NextUrl, page.NextUrl).SetProperty(x => x.UpdatedAt, receivedAt)
                .SetProperty(x => x.Version, x => x.Version + 1), cancellationToken);

        if (updated != 1)
            throw new InvalidOperationException("The locked provider checkpoint could not be updated.");

        await transaction.CommitAsync(cancellationToken);
        return true;
    }

    private async Task<HashSet<string>> ReadReceiptsAsync(string issuer, string[] ids, CancellationToken cancellationToken)
    {
        if (ids.Length == 0)
            return new(StringComparer.Ordinal);

        var (names, parameters) = EncodedParameters(issuer, ids, 257);
#pragma warning disable EF1002 // Names are generated parameter placeholders; identifier values are parameters.
        var rows = await db.Database.SqlQueryRaw<byte[]>(
            $"SELECT EventId AS [Value] FROM dbo.ProviderEventReceipts WHERE Issuer = @issuer AND EventId IN ({names})", parameters)
            .ToArrayAsync(cancellationToken);
#pragma warning restore EF1002
        return rows.Select(Convert.ToHexString).ToHashSet(StringComparer.Ordinal);
    }

    private async Task<Dictionary<string, Guid>> ReadUsersAsync(string issuer, string[] subjects, CancellationToken cancellationToken)
    {
        if (subjects.Length == 0)
            return new(StringComparer.Ordinal);

        var (names, parameters) = EncodedParameters(issuer, subjects, 513);
#pragma warning disable EF1002 // Names are generated parameter placeholders; identifier values are parameters.
        var rows = await db.Database.SqlQueryRaw<IdentityLookup>(
            $"SELECT Subject, UserId FROM dbo.ExternalIdentities WHERE Issuer = @issuer AND Subject IN ({names})", parameters)
            .ToArrayAsync(cancellationToken);
#pragma warning restore EF1002
        return rows.ToDictionary(row => Convert.ToHexString(row.Subject), row => row.UserId, StringComparer.Ordinal);
    }

    private static string BinaryKey(string value) => Convert.ToHexString(OrdinalString.Encode(value));

    private static (string Names, object[] Parameters) EncodedParameters(string issuer, string[] values, int length)
    {
        var parameters = new List<object>(values.Length + 1)
        {
            new SqlParameter("@issuer", SqlDbType.VarBinary, 513) { Value = OrdinalString.Encode(issuer) }
        };
        var names = new string[values.Length];

        for (var i = 0; i < values.Length; i++)
        {
            names[i] = $"@value{i}";
            parameters.Add(new SqlParameter(names[i], SqlDbType.VarBinary, length) { Value = OrdinalString.Encode(values[i]) });
        }

        return (string.Join(", ", names), [.. parameters]);
    }

    private sealed class IdentityLookup
    {
        /// <summary>Gets or sets the provider subject encoded as a terminated ordinal string.</summary>
        public byte[] Subject { get; set; } = [];

        /// <summary>Gets or sets the local user linked to the provider subject.</summary>
        public Guid UserId { get; set; }
    }

    /// <summary>Acquires issuer-specific checkpoint locks in the current transaction.</summary>
    /// <param name="issuer">The checkpoint issuer.</param>
    /// <param name="cancellationToken">The token used to cancel lock acquisition.</param>
    /// <returns>A task representing the asynchronous operation.</returns>
    internal async Task LockCheckpointAsync(string issuer, CancellationToken cancellationToken)
    {
        var issuerHash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(issuer)));
        // Acquire the legacy resource first so older workers remain synchronized.
        var legacyResource = "Auth.ProviderLog." + issuerHash;
        var resource = "Identity.ProviderLog." + issuerHash;
        var encodedIssuer = OrdinalString.Encode(issuer);
        await db.Database.ExecuteSqlInterpolatedAsync($"""
            DECLARE @result int;
            EXEC @result = sys.sp_getapplock @Resource = {legacyResource}, @LockMode = 'Exclusive',
                @LockOwner = 'Transaction', @LockTimeout = 30000, @DbPrincipal = 'public';
            IF @result < 0 THROW 51000, 'Could not acquire the provider checkpoint lock.', 1;
            EXEC @result = sys.sp_getapplock @Resource = {resource}, @LockMode = 'Exclusive',
                @LockOwner = 'Transaction', @LockTimeout = 30000, @DbPrincipal = 'public';
            IF @result < 0 THROW 51000, 'Could not acquire the provider checkpoint lock.', 1;
            SELECT Issuer FROM dbo.ProviderIngestionCheckpoints WITH (UPDLOCK, HOLDLOCK) WHERE Issuer = {encodedIssuer};
            """, cancellationToken);
    }
}

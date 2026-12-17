using System.Collections.Concurrent;
using System.Text;
using System.Text.Json;
using Identity.Application.Features.Users.Deletion;
using Identity.Infrastructure.Persistence.Operations;

namespace Identity.Infrastructure.Persistence.Users.Deletion;

/// <summary>Checks the guarded local database and a live, matching account retry worker.</summary>
public sealed class DevelopmentAccountDeletionGate : IDevelopmentAccountDeletionGate, IDisposable
{
    private static readonly TimeSpan LeaseLifetime = TimeSpan.FromMinutes(2);
    // Unix byte-range locks are process-wide; avoid probing our own lock through another descriptor.
    private static readonly ConcurrentDictionary<string, WorkerLease> LocalLeases =
        new(OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal);
    private readonly DevelopmentDeletionRuntime runtime;
    private readonly string path;
    private readonly string issuer;
    private readonly TimeProvider clock;
    private readonly CancellationTokenSource revoked = new();
    private WorkerLease? owned;

    /// <summary>Creates a default-inactive gate tied to the active enrollment and verified runtime.</summary>
    /// <param name="issuer">The identity provider issuer.</param>
    /// <param name="runtime">The verified development deletion runtime.</param>
    /// <param name="enrollment">The active deletion enrollment.</param>
    /// <param name="clock">The optional clock used for lease expiry.</param>
    public DevelopmentAccountDeletionGate(DevelopmentDeletionRuntime runtime, DevelopmentDeletionEnrollment enrollment, string issuer,
        TimeProvider? clock = null)
    {
        this.runtime = runtime ?? throw new ArgumentNullException(nameof(runtime));
        ArgumentNullException.ThrowIfNull(enrollment);
        ArgumentException.ThrowIfNullOrWhiteSpace(issuer);
        if (!enrollment.IsEnrolled || !runtime.TryGetVerifiedIdentity(out _, out _))
            throw new InvalidOperationException("The enrolled database has not passed the startup guard.");
        path = enrollment.JournalPath + ".account-worker";
        this.issuer = issuer;
        this.clock = clock ?? TimeProvider.System;
    }

    /// <inheritdoc />
    public bool IsGuardActive => !revoked.IsCancellationRequested && runtime.TryGetVerifiedIdentity(out _, out _);
    /// <inheritdoc />
    public bool IsRetryWorkerActive => IsGuardActive && (owned?.IsLive ?? Probe());
    /// <inheritdoc />
    public bool CanRunRecovery => IsGuardActive && IsRetryWorkerActive;
    /// <inheritdoc />
    public CancellationToken RevocationToken => revoked.Token;

    /// <summary>Acquires the exclusive account deletion recovery worker lease.</summary>
    /// <returns>The acquired lease, which must be disposed by the owner.</returns>
    internal WorkerLease AcquireWorkerLease()
    {
        if (OperatingSystem.IsMacOS())
            throw new InvalidOperationException("The account worker lease is unavailable on this platform.");
        if (!IsGuardActive || owned is not null || !runtime.TryGetVerifiedIdentity(out var server, out var database))
            throw new InvalidOperationException("The account worker cannot acquire its lease.");
        using var probe = OpenProbe();
        if (LocalLeases.ContainsKey(path))
            throw new IOException("An account worker already holds the lease in this process.");
        var marker = new FileStream(path + ".held", FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.ReadWrite);
        try
        {
            marker.Lock(0, 1);
            var stream = new FileStream(path, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.ReadWrite);
            try
            {
                var lease = new WorkerLease(stream, marker, path, server, database, issuer, clock);
                lease.Renew();
                if (!LocalLeases.TryAdd(path, lease))
                    throw new IOException("An account worker already holds the lease in this process.");
                owned = lease;
                return lease;
            }
            catch
            {
                stream.Dispose();
                throw;
            }
        }
        catch
        {
            marker.Dispose();
            throw;
        }
    }

    /// <summary>Renews the currently owned recovery worker lease.</summary>
    internal void RenewWorkerLease()
    {
        using var probe = OpenProbe();
        (owned ?? throw new InvalidOperationException("The account worker lease is unavailable.")).Renew();
    }

    /// <inheritdoc />
    public void Dispose()
    {
        revoked.Cancel();
        owned?.Dispose();
        revoked.Dispose();
    }

    private bool Probe()
    {
        if (OperatingSystem.IsMacOS())
            return false;
        if (!runtime.TryGetVerifiedIdentity(out var server, out var database))
            return false;
        try
        {
            using var probe = OpenProbe();
            if (LocalLeases.TryGetValue(path, out var localLease))
                return localLease.IsLive && localLease.Matches(server, database, issuer);
            LeaseRecord? record;
            using (var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                record = JsonSerializer.Deserialize<LeaseRecord>(stream);
            var now = clock.GetUtcNow();
            if (record is null || record.Server != server || record.Database != database || record.Issuer != issuer ||
                record.Expires <= now || record.Expires > now + LeaseLifetime)
                return false;
            using var marker = new FileStream(path + ".held", FileMode.Open, FileAccess.ReadWrite, FileShare.ReadWrite);
            try { marker.Lock(0, 1); }
            catch (IOException exception) when (IsLockViolation(exception)) { return true; }
            marker.Unlock(0, 1);
            return false;
        }
        catch (IOException) { return false; }
        catch (UnauthorizedAccessException) { return false; }
        catch (JsonException) { return false; }
    }

    private FileStream OpenProbe()
    {
        for (var attempt = 0; ; attempt++)
        {
            try { return new FileStream(path + ".probe", FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None); }
            catch (IOException exception) when (IsSharingViolation(exception) && attempt < 9)
            {
                Thread.Sleep(10);
            }
        }
    }

    private static bool IsSharingViolation(IOException exception) => (exception.HResult & 0xffff) is 11 or 32 or 33;
    private static bool IsLockViolation(IOException exception) => (exception.HResult & 0xffff) is 11 or 33;

    /// <summary>Maintains an exclusive, renewable recovery worker lease.</summary>
    /// <param name="stream">The stream used to write the lease record.</param>
    /// <param name="marker">The stream holding the exclusive marker lock.</param>
    /// <param name="path">The lease path.</param>
    /// <param name="server">The guarded database server.</param>
    /// <param name="database">The guarded database name.</param>
    /// <param name="issuer">The identity provider issuer.</param>
    /// <param name="clock">The lease clock.</param>
    internal sealed class WorkerLease(FileStream stream, FileStream marker, string path, string server, string database, string issuer, TimeProvider clock) : IDisposable
    {
        private DateTimeOffset expiry;
        private int disposed;
        /// <summary>Gets whether the lease remains active and unexpired.</summary>
        internal bool IsLive => Volatile.Read(ref disposed) == 0 && expiry > clock.GetUtcNow() && expiry <= clock.GetUtcNow() + LeaseLifetime;

        /// <summary>Checks whether the lease targets the expected database and issuer.</summary>
        /// <param name="expectedServer">The expected database server.</param>
        /// <param name="expectedDatabase">The expected database name.</param>
        /// <param name="expectedIssuer">The expected identity provider issuer.</param>
        /// <returns>Whether all three values match.</returns>
        internal bool Matches(string expectedServer, string expectedDatabase, string expectedIssuer) =>
            server == expectedServer && database == expectedDatabase && issuer == expectedIssuer;

        /// <summary>Extends and persists the lease expiration.</summary>
        internal void Renew()
        {
            if (Volatile.Read(ref disposed) != 0) throw new ObjectDisposedException(nameof(WorkerLease));
            expiry = clock.GetUtcNow() + LeaseLifetime;
            var bytes = Encoding.UTF8.GetBytes(JsonSerializer.Serialize(new LeaseRecord(server, database, issuer, expiry)));
            stream.Position = 0;
            stream.SetLength(0);
            stream.Write(bytes);
            stream.Flush(true);
        }

        /// <inheritdoc />
        public void Dispose()
        {
            if (Interlocked.Exchange(ref disposed, 1) != 0)
                return;
            try { stream.Dispose(); }
            finally
            {
                try { marker.Dispose(); }
                finally { LocalLeases.TryRemove(path, out _); }
            }
        }
    }

    private sealed record LeaseRecord(string Server, string Database, string Issuer, DateTimeOffset Expires);
}

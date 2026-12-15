using System.Text;
using System.Text.Json;
using Identity.Application.Features.Users.Deletion;
using Identity.Infrastructure.Persistence.Operations;

namespace Identity.Infrastructure.Persistence.Users.Deletion;

/// <summary>Checks the guarded local database and a live, matching account retry worker.</summary>
public sealed class DevelopmentAccountDeletionGate : IDevelopmentAccountDeletionGate, IDisposable
{
    private static readonly TimeSpan LeaseLifetime = TimeSpan.FromMinutes(2);
    private readonly DevelopmentDeletionRuntime runtime;
    private readonly string path;
    private readonly string issuer;
    private readonly TimeProvider clock;
    private readonly CancellationTokenSource revoked = new();
    private WorkerLease? owned;

    /// <summary>Creates a default-inactive gate tied to the active enrollment and verified runtime.</summary>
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

    internal WorkerLease AcquireWorkerLease()
    {
        if (OperatingSystem.IsMacOS())
            throw new InvalidOperationException("The account worker lease is unavailable on this platform.");
        if (!IsGuardActive || owned is not null || !runtime.TryGetVerifiedIdentity(out var server, out var database))
            throw new InvalidOperationException("The account worker cannot acquire its lease.");
        using var probe = OpenProbe();
        var marker = new FileStream(path + ".held", FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.ReadWrite);
        try
        {
            marker.Lock(0, 1);
            var stream = new FileStream(path, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.ReadWrite);
            try
            {
                var lease = new WorkerLease(stream, marker, server, database, issuer, clock);
                lease.Renew();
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

    internal sealed class WorkerLease(FileStream stream, FileStream marker, string server, string database, string issuer, TimeProvider clock) : IDisposable
    {
        private DateTimeOffset expiry;
        private bool disposed;
        internal bool IsLive => !disposed && expiry > clock.GetUtcNow() && expiry <= clock.GetUtcNow() + LeaseLifetime;

        internal void Renew()
        {
            if (disposed) throw new ObjectDisposedException(nameof(WorkerLease));
            expiry = clock.GetUtcNow() + LeaseLifetime;
            var bytes = Encoding.UTF8.GetBytes(JsonSerializer.Serialize(new LeaseRecord(server, database, issuer, expiry)));
            stream.Position = 0;
            stream.SetLength(0);
            stream.Write(bytes);
            stream.Flush(true);
        }

        public void Dispose()
        {
            disposed = true;
            try { stream.Dispose(); }
            finally { marker.Dispose(); }
        }
    }

    private sealed record LeaseRecord(string Server, string Database, string Issuer, DateTimeOffset Expires);
}

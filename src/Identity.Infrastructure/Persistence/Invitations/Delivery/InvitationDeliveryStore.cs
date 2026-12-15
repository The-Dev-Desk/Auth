using Identity.Application.Features.Invitations.Delivery;
using Identity.Application.Features.Invitations.Secrets;
using Identity.Infrastructure.Persistence.Database;
using Identity.Infrastructure.Persistence.Entities;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace Identity.Infrastructure.Persistence.Invitations.Delivery;

/// <summary>Claims invitation delivery leases and manages protected content, retries, and expired-secret cleanup.</summary>
/// <param name="db">The authentication database context.</param>
internal sealed class InvitationDeliveryStore(IdentityDbContext db) : IInvitationDeliveryStore
{
    /// <inheritdoc />
    public async Task<IReadOnlyList<LeasedInvitationDelivery>> ClaimAsync(string workerId, int maximumCount, int maxAttempts,
        TimeSpan leaseDuration, CancellationToken cancellationToken)
    {
        if (workerId is not { Length: > 0 and <= 64 } || !workerId.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_'))
            throw new ArgumentException("The worker ID is invalid.", nameof(workerId));

        if (maximumCount is < 1 or > 100)
            throw new ArgumentOutOfRangeException(nameof(maximumCount));

        if (maxAttempts is < 1 or > 100)
            throw new ArgumentOutOfRangeException(nameof(maxAttempts));

        if (leaseDuration < TimeSpan.FromSeconds(5) || leaseDuration > TimeSpan.FromMinutes(15))
            throw new ArgumentOutOfRangeException(nameof(leaseDuration));

        var leaseOwner = $"{workerId}:{Guid.NewGuid():N}";
        await db.Database.OpenConnectionAsync(cancellationToken);

        try
        {
            await using var command = CreateCommand("""
                WITH candidates AS (
                    SELECT TOP (@count) secret.MessageId
                    FROM dbo.OutboxSecrets AS secret WITH (UPDLOCK, READPAST, READCOMMITTEDLOCK)
                    JOIN dbo.Invitations AS invitation ON invitation.Id = secret.InvitationId AND invitation.OrganizationId = secret.OrganizationId
                    JOIN dbo.Organizations AS organization ON organization.Id = secret.OrganizationId
                    WHERE secret.ExpiresAt > SYSUTCDATETIME() AND invitation.ExpiresAt > SYSUTCDATETIME()
                      AND invitation.Status = N'pending' AND organization.Status = N'active'
                      AND ((secret.DeliveryStatus = N'pending' AND secret.DeliveryAvailableAt <= SYSUTCDATETIME())
                        OR (secret.DeliveryStatus = N'processing' AND secret.DeliveryLeaseUntil <= SYSUTCDATETIME()))
                    ORDER BY secret.DeliveryAvailableAt, secret.MessageId
                )
                UPDATE secret SET
                    DeliveryStatus = CASE WHEN DeliveryAttempts >= @maxAttempts THEN N'failed' ELSE N'processing' END,
                    DeliveryLeaseOwner = CASE WHEN DeliveryAttempts >= @maxAttempts THEN NULL ELSE @leaseOwner END,
                    DeliveryLeaseUntil = CASE WHEN DeliveryAttempts >= @maxAttempts THEN NULL ELSE DATEADD(NANOSECOND, @nanoseconds, DATEADD(SECOND, @seconds, SYSUTCDATETIME())) END,
                    DeliveryLastError = CASE WHEN DeliveryAttempts >= @maxAttempts THEN N'lease_exhausted' ELSE DeliveryLastError END,
                    DeliveryAttempts = CASE WHEN DeliveryAttempts >= @maxAttempts THEN DeliveryAttempts ELSE DeliveryAttempts + 1 END
                OUTPUT inserted.MessageId, inserted.OrganizationId, inserted.InvitationId, inserted.DeliveryLeaseOwner, inserted.DeliveryAttempts, inserted.DeliveryStatus
                FROM dbo.OutboxSecrets AS secret JOIN candidates ON candidates.MessageId = secret.MessageId;
                """);
            command.Parameters.AddWithValue("@count", maximumCount);
            command.Parameters.AddWithValue("@maxAttempts", maxAttempts);
            command.Parameters.AddWithValue("@leaseOwner", leaseOwner);
            AddDuration(command, leaseDuration);
            await using var reader = await command.ExecuteReaderAsync(cancellationToken);
            var results = new List<LeasedInvitationDelivery>();
            while (await reader.ReadAsync(cancellationToken))
            {
                if (reader.GetString(5) == "processing")
                    results.Add(new LeasedInvitationDelivery(reader.GetGuid(0), reader.GetGuid(1), reader.GetGuid(2), reader.GetString(3), reader.GetInt32(4)));
            }

            return results;
        }
        finally
        {
            await db.Database.CloseConnectionAsync();
        }
    }

    /// <inheritdoc />
    public async Task<InvitationDeliveryContent?> ReadAsync(LeasedInvitationDelivery lease, CancellationToken cancellationToken)
    {
        ValidateLease(lease);
        var row = await (from secret in db.Set<OutboxSecret>().AsNoTracking()
                         join invitation in db.Set<Invitation>().AsNoTracking() on new { secret.OrganizationId, Id = secret.InvitationId } equals new { invitation.OrganizationId, invitation.Id }
                         join organization in db.Set<Organization>().AsNoTracking() on secret.OrganizationId equals organization.Id
                         where secret.MessageId == lease.MessageId && secret.OrganizationId == lease.OrganizationId && secret.InvitationId == lease.InvitationId &&
                             secret.DeliveryStatus == "processing" && secret.DeliveryLeaseOwner == lease.LeaseOwner &&
                             EF.Functions.DataLength(secret.DeliveryLeaseOwner) == lease.LeaseOwner.Length * 2 &&
                             secret.DeliveryLeaseUntil > DateTimeOffset.UtcNow && secret.ExpiresAt > DateTimeOffset.UtcNow &&
                             invitation.Status == "pending" && invitation.ExpiresAt > DateTimeOffset.UtcNow && organization.Status == "active"
                         select new { invitation.Email, OrganizationName = organization.Name, secret.KeyVersion, secret.Nonce, secret.Ciphertext, secret.Tag }).SingleOrDefaultAsync(cancellationToken);
        return row is null ? null : new InvitationDeliveryContent(row.Email, row.OrganizationName, new ProtectedInvitationSecret(row.KeyVersion, row.Nonce, row.Ciphertext, row.Tag));
    }

    /// <inheritdoc />
    public async Task<bool> CompleteAsync(LeasedInvitationDelivery lease, CancellationToken cancellationToken)
    {
        ValidateLease(lease);
        var deleted = await db.Set<OutboxSecret>().Where(x => x.MessageId == lease.MessageId && x.OrganizationId == lease.OrganizationId &&
            x.InvitationId == lease.InvitationId && x.DeliveryStatus == "processing" && x.DeliveryLeaseOwner == lease.LeaseOwner &&
            EF.Functions.DataLength(x.DeliveryLeaseOwner) == lease.LeaseOwner.Length * 2 &&
            x.DeliveryLeaseUntil > DateTimeOffset.UtcNow).ExecuteDeleteAsync(cancellationToken);
        return deleted == 1;
    }

    /// <inheritdoc />
    public async Task<InvitationDeliveryRetryResult> RetryAsync(LeasedInvitationDelivery lease, int maxAttempts, TimeSpan delay,
        bool permanent, string failureCode, CancellationToken cancellationToken)
    {
        ValidateLease(lease);

        if (maxAttempts is < 1 or > 100)
            throw new ArgumentOutOfRangeException(nameof(maxAttempts));

        if (delay < TimeSpan.Zero || delay > TimeSpan.FromDays(1))
            throw new ArgumentOutOfRangeException(nameof(delay));

        if (failureCode is not { Length: > 0 and <= 64 } || !failureCode.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_'))
            throw new ArgumentException("The failure code must be a non-sensitive identifier.", nameof(failureCode));

        await db.Database.OpenConnectionAsync(cancellationToken);

        try
        {
            await using var command = CreateCommand("""
                UPDATE dbo.OutboxSecrets SET
                    DeliveryStatus = CASE WHEN @permanent = 1 OR DeliveryAttempts >= @maxAttempts THEN N'failed' ELSE N'pending' END,
                    DeliveryAvailableAt = DATEADD(NANOSECOND, @nanoseconds, DATEADD(SECOND, @seconds, SYSUTCDATETIME())),
                    DeliveryLeaseOwner = NULL, DeliveryLeaseUntil = NULL, DeliveryLastError = @failureCode
                OUTPUT inserted.DeliveryStatus
                WHERE MessageId = @id AND OrganizationId = @organizationId AND InvitationId = @invitationId
                    AND DeliveryStatus = N'processing' AND DeliveryLeaseOwner = @leaseOwner
                    AND DATALENGTH(DeliveryLeaseOwner) = DATALENGTH(@leaseOwner) AND DeliveryLeaseUntil > SYSUTCDATETIME();
                """);
            command.Parameters.AddWithValue("@id", lease.MessageId);
            command.Parameters.AddWithValue("@organizationId", lease.OrganizationId);
            command.Parameters.AddWithValue("@invitationId", lease.InvitationId);
            command.Parameters.AddWithValue("@leaseOwner", lease.LeaseOwner);
            command.Parameters.AddWithValue("@permanent", permanent);
            command.Parameters.AddWithValue("@maxAttempts", maxAttempts);
            command.Parameters.AddWithValue("@failureCode", failureCode);
            AddDuration(command, delay);
            var status = (string?)await command.ExecuteScalarAsync(cancellationToken);
            return status switch
            {
                "pending" => InvitationDeliveryRetryResult.Scheduled,
                "failed" => InvitationDeliveryRetryResult.DeadLettered,
                null => InvitationDeliveryRetryResult.LeaseLost,
                _ => throw new InvalidOperationException("The database returned an unexpected delivery status.")
            };
        }
        finally
        {
            await db.Database.CloseConnectionAsync();
        }
    }

    /// <inheritdoc />
    public async Task<int> DeleteExpiredSecretsAsync(int maximumCount, CancellationToken cancellationToken)
    {
        if (maximumCount is < 1 or > 1000)
            throw new ArgumentOutOfRangeException(nameof(maximumCount));

        return await db.Database.ExecuteSqlInterpolatedAsync($"""
            WITH expired AS (
                SELECT TOP ({maximumCount}) * FROM dbo.OutboxSecrets WITH (UPDLOCK, READPAST, READCOMMITTEDLOCK)
                WHERE ExpiresAt <= SYSUTCDATETIME() AND (DeliveryStatus <> N'processing' OR DeliveryLeaseUntil <= SYSUTCDATETIME())
                ORDER BY ExpiresAt, MessageId
            )
            DELETE FROM expired;
            """, cancellationToken);
    }

    private static void AddDuration(SqlCommand command, TimeSpan duration)
    {
        command.Parameters.AddWithValue("@seconds", checked((int)(duration.Ticks / TimeSpan.TicksPerSecond)));
        command.Parameters.AddWithValue("@nanoseconds", checked((int)(duration.Ticks % TimeSpan.TicksPerSecond * 100)));
    }

    private static void ValidateLease(LeasedInvitationDelivery lease)
    {
        ArgumentNullException.ThrowIfNull(lease);

        if (lease.MessageId == Guid.Empty || lease.OrganizationId == Guid.Empty || lease.InvitationId == Guid.Empty ||
            string.IsNullOrWhiteSpace(lease.LeaseOwner) || lease.LeaseOwner.Length > 128)
            throw new ArgumentException("The invitation delivery lease is invalid.", nameof(lease));
    }

    private SqlCommand CreateCommand(string sql)
    {
        if (db.Database.GetDbConnection() is not SqlConnection connection)
            throw new InvalidOperationException("Invitation delivery requires SQL Server.");

        return new SqlCommand(sql, connection, (SqlTransaction?)db.Database.CurrentTransaction?.GetDbTransaction());
    }
}

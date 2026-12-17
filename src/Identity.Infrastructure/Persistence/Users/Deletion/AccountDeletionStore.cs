using System.Data;
using System.Transactions;
using Identity.Application.Features.Users.Deletion;
using Identity.Application.Validation;
using Identity.Infrastructure.Persistence.Database;
using Identity.Infrastructure.Persistence.Identifiers;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace Identity.Infrastructure.Persistence.Users.Deletion;

/// <summary>Unregistered SQL primitive for account deletion; it does not coordinate the deletion journal.</summary>
/// <param name="db">An independent context using the dedicated deletion role.</param>
internal sealed class AccountDeletionStore(IdentityDbContext db)
{
    /// <summary>Blocks an eligible user and records the caller's stable operation identifier atomically.</summary>
    /// <remarks>This is not safe to invoke until external journal and restore coordination are integrated.</remarks>
    /// <param name="issuer">The identity provider issuer.</param>
    /// <param name="subject">The provider-issued subject.</param>
    /// <param name="operationId">The operation identifier.</param>
    /// <param name="correlationId">The audit correlation identifier.</param>
    /// <param name="cancellationToken">A token for cancelling the operation.</param>
    /// <returns>The account deletion preparation result.</returns>
    public Task<AccountDeletionPreparation> PrepareAsync(string issuer, string subject, Guid operationId,
        string correlationId, CancellationToken cancellationToken) =>
        PrepareCoreAsync(issuer, subject, null, operationId, correlationId, cancellationToken);

    /// <summary>Atomically verifies the provider identity belongs to the expected user before blocking.</summary>
    /// <param name="issuer">The identity provider issuer.</param>
    /// <param name="subject">The provider-issued subject.</param>
    /// <param name="userId">The user identifier.</param>
    /// <param name="operationId">The operation identifier.</param>
    /// <param name="correlationId">The audit correlation identifier.</param>
    /// <param name="cancellationToken">A token for cancelling the operation.</param>
    /// <returns>The account deletion preparation result.</returns>
    public Task<AccountDeletionPreparation> PrepareForUserAsync(string issuer, string subject, Guid userId,
        Guid operationId, string correlationId, CancellationToken cancellationToken)
    {
        if (userId == Guid.Empty)
            throw new ArgumentException("The user identifier is empty.", nameof(userId));
        return PrepareCoreAsync(issuer, subject, userId, operationId, correlationId, cancellationToken);
    }

    private async Task<AccountDeletionPreparation> PrepareCoreAsync(string issuer, string subject, Guid? expectedUserId,
        Guid operationId, string correlationId, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(issuer);
        ArgumentException.ThrowIfNullOrWhiteSpace(subject);
        Validate(operationId, correlationId);
        var issuerBytes = OrdinalString.Encode(issuer);
        var subjectBytes = OrdinalString.Encode(subject);
        if (issuerBytes.Length > 513 || subjectBytes.Length > 513)
            throw new ArgumentException("Identity identifiers are too long.");
        EnsureIndependent();
        await db.Database.OpenConnectionAsync(cancellationToken);
        try
        {
            await using var command = CreateCommand(expectedUserId is null
                ? "dbo.usp_PrepareAccountDeletion" : "dbo.usp_PrepareAccountDeletionForUser", operationId, correlationId);
            command.Parameters.Add("@Issuer", SqlDbType.VarBinary, 513).Value = issuerBytes;
            command.Parameters.Add("@Subject", SqlDbType.VarBinary, 513).Value = subjectBytes;
            if (expectedUserId is not null)
                command.Parameters.Add("@ExpectedUserId", SqlDbType.UniqueIdentifier).Value = expectedUserId.Value;
            await using var reader = await command.ExecuteReaderAsync(cancellationToken);
            if (!await reader.ReadAsync(cancellationToken))
                throw new InvalidOperationException("Account deletion returned no result.");
            return reader.GetInt32(0) switch
            {
                0 => new(AccountDeletionPreparationStatus.Inaccessible),
                1 => new(AccountDeletionPreparationStatus.OwnershipTransferRequired),
                2 when !reader.IsDBNull(1) => new(AccountDeletionPreparationStatus.Ready, reader.GetGuid(1), operationId),
                _ => throw new InvalidOperationException("Account deletion returned an invalid result.")
            };
        }
        finally { await db.Database.CloseConnectionAsync(); }
    }

    /// <summary>Idempotently removes memberships and anonymizes the blocked user profile.</summary>
    /// <param name="userId">The user identifier.</param>
    /// <param name="operationId">The operation identifier.</param>
    /// <param name="correlationId">The audit correlation identifier.</param>
    /// <param name="cancellationToken">A token for cancelling the operation.</param>
    /// <returns>A task representing the asynchronous operation.</returns>
    public Task CompleteAsync(Guid userId, Guid operationId, string correlationId, CancellationToken cancellationToken) =>
        CompleteCoreAsync(userId, operationId, correlationId, false, cancellationToken);

    /// <summary>Finalizes only if the complete provider-identity snapshot remains unchanged.</summary>
    /// <param name="userId">The user identifier.</param>
    /// <param name="operationId">The operation identifier.</param>
    /// <param name="correlationId">The audit correlation identifier.</param>
    /// <param name="cancellationToken">A token for cancelling the operation.</param>
    /// <returns>A task representing the asynchronous operation.</returns>
    public Task CompleteCheckedAsync(Guid userId, Guid operationId, string correlationId, CancellationToken cancellationToken) =>
        CompleteCoreAsync(userId, operationId, correlationId, true, cancellationToken);

    private async Task CompleteCoreAsync(Guid userId, Guid operationId, string correlationId, bool checkIdentities,
        CancellationToken cancellationToken)
    {
        if (userId == Guid.Empty)
            throw new ArgumentException("The user identifier is empty.", nameof(userId));
        Validate(operationId, correlationId);
        EnsureIndependent();
        await db.Database.OpenConnectionAsync(cancellationToken);
        try
        {
            await using var command = CreateCommand(checkIdentities
                ? "dbo.usp_CompleteAccountDeletionChecked" : "dbo.usp_CompleteAccountDeletion", operationId, correlationId);
            command.Parameters.Add("@UserId", SqlDbType.UniqueIdentifier).Value = userId;
            await command.ExecuteNonQueryAsync(cancellationToken);
        }
        finally { await db.Database.CloseConnectionAsync(); }
    }

    /// <summary>Reads all requests and their linked provider identities for an isolated recovery worker.</summary>
    /// <remarks>Provider identifiers are sensitive. Do not log them or return them from an API.</remarks>
    /// <param name="cancellationToken">A token for cancelling the operation.</param>
    /// <returns>The account deletion requests.</returns>
    public async Task<IReadOnlyList<AccountDeletionRequest>> ListRequestsAsync(CancellationToken cancellationToken)
    {
        EnsureIndependent();
        await db.Database.OpenConnectionAsync(cancellationToken);
        try
        {
            await using var command = new SqlCommand("dbo.usp_ListAccountDeletionRequests",
                (SqlConnection)db.Database.GetDbConnection())
            { CommandType = CommandType.StoredProcedure };
            await using var reader = await command.ExecuteReaderAsync(cancellationToken);
            var requests = new List<AccountDeletionRequest>();
            while (await reader.ReadAsync(cancellationToken))
            {
                var operationId = reader.GetGuid(0);
                var userId = reader.GetGuid(1);
                var completed = reader.GetBoolean(2);
                var identity = new AccountDeletionIdentity(OrdinalString.Decode(reader.GetFieldValue<byte[]>(3)),
                    OrdinalString.Decode(reader.GetFieldValue<byte[]>(4)));
                if (requests.Count == 0 || requests[^1].OperationId != operationId)
                    requests.Add(new AccountDeletionRequest(operationId, userId, completed));
                var request = requests[^1];
                if (request.UserId != userId || request.Completed != completed)
                    throw new InvalidOperationException("Account deletion recovery returned inconsistent state.");
                request.AddIdentity(identity);
            }
            return requests;
        }
        finally { await db.Database.CloseConnectionAsync(); }
    }

    /// <summary>Checks whether the matching request is absent, blocked, or fully finalized.</summary>
    /// <param name="operationId">The operation identifier.</param>
    /// <param name="userId">The user identifier.</param>
    /// <param name="cancellationToken">A token for cancelling the operation.</param>
    /// <returns>The account deletion verification result.</returns>
    public async Task<AccountDeletionVerification> VerifyAsync(Guid operationId, Guid userId, CancellationToken cancellationToken)
    {
        if (operationId == Guid.Empty || userId == Guid.Empty)
            throw new ArgumentException("Operation and user identifiers must be nonempty.");
        EnsureIndependent();
        await db.Database.OpenConnectionAsync(cancellationToken);
        try
        {
            await using var command = new SqlCommand("dbo.usp_VerifyAccountDeletion",
                (SqlConnection)db.Database.GetDbConnection())
            { CommandType = CommandType.StoredProcedure };
            command.Parameters.Add("@OperationId", SqlDbType.UniqueIdentifier).Value = operationId;
            command.Parameters.Add("@UserId", SqlDbType.UniqueIdentifier).Value = userId;
            var result = (int)(await command.ExecuteScalarAsync(cancellationToken))!;
            return result switch
            {
                0 => AccountDeletionVerification.NotRecorded,
                1 => AccountDeletionVerification.Blocked,
                2 => AccountDeletionVerification.Completed,
                _ => throw new InvalidOperationException("Account deletion recovery returned an invalid state.")
            };
        }
        finally { await db.Database.CloseConnectionAsync(); }
    }

    private SqlCommand CreateCommand(string name, Guid operationId, string correlationId)
    {
        var command = new SqlCommand(name, (SqlConnection)db.Database.GetDbConnection()) { CommandType = CommandType.StoredProcedure };
        command.Parameters.Add("@OperationId", SqlDbType.UniqueIdentifier).Value = operationId;
        command.Parameters.Add("@CorrelationId", SqlDbType.NVarChar, 64).Value = correlationId;
        return command;
    }

    private static void Validate(Guid operationId, string correlationId)
    {
        if (operationId == Guid.Empty)
            throw new ArgumentException("The operation identifier is empty.", nameof(operationId));
        if (!RequestIdentifierValidation.IsValidCorrelationId(correlationId))
            throw new ArgumentException("The correlation identifier is invalid.", nameof(correlationId));
    }

    /// <summary>A sensitive provider identity retained for account deletion recovery.</summary>
    /// <param name="issuer">The identity provider issuer.</param>
    /// <param name="subject">The provider-issued subject.</param>
    internal sealed class AccountDeletionIdentity(string issuer, string subject)
    {
        /// <summary>Gets the provider issuer.</summary>
        public string Issuer { get; } = issuer;
        /// <summary>Gets the provider subject.</summary>
        public string Subject { get; } = subject;
    }

    /// <summary>A deletion request and all of its retained provider identities.</summary>
    /// <param name="operationId">The operation identifier.</param>
    /// <param name="userId">The user identifier.</param>
    /// <param name="completed">Whether local finalization completed.</param>
    internal sealed class AccountDeletionRequest(Guid operationId, Guid userId, bool completed)
    {
        private readonly List<AccountDeletionIdentity> identities = [];
        /// <summary>Gets the stable operation identifier.</summary>
        public Guid OperationId { get; } = operationId;
        /// <summary>Gets the local user identifier.</summary>
        public Guid UserId { get; } = userId;
        /// <summary>Gets whether local finalization completed.</summary>
        public bool Completed { get; } = completed;
        /// <summary>Gets all linked provider identities.</summary>
        public IReadOnlyList<AccountDeletionIdentity> Identities => identities;
        /// <summary>Adds a linked provider identity to the request.</summary>
        /// <param name="identity">The linked identity.</param>
        internal void AddIdentity(AccountDeletionIdentity identity) => identities.Add(identity);
    }

    /// <summary>Verification of a deletion operation and its local state.</summary>
    internal enum AccountDeletionVerification
    {
        /// <summary>No marker is recorded for either identifier.</summary>
        NotRecorded,
        /// <summary>The request exists and the account is blocked.</summary>
        Blocked,
        /// <summary>The request is finalized and the account remains blocked and anonymized.</summary>
        Completed
    }

    private void EnsureIndependent()
    {
        if (db.Database.CurrentTransaction is not null || Transaction.Current is not null)
            throw new InvalidOperationException("Account deletion requires an independent transaction.");
    }
}

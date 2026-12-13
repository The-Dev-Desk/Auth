using System.Security.Cryptography;
using Identity.Application.Features.Invitations.Create;
using Identity.Application.Features.Invitations.Secrets;
using Identity.Infrastructure.Persistence.Database;
using Microsoft.EntityFrameworkCore;

namespace Identity.Infrastructure.Persistence.Invitations.Create;

/// <summary>Prepares protected invitation credentials and starts invitation creation transactions.</summary>
/// <param name="db">The authentication database context.</param>
/// <param name="protector">The versioned invitation token protector.</param>
/// <param name="timeProvider">The clock used to timestamp audit records and evaluate expiry.</param>
internal sealed class InvitationCreationStore(IdentityDbContext db, IInvitationSecretProtector protector, TimeProvider timeProvider) : IInvitationCreationStore
{
    /// <inheritdoc />
    public async Task<IInvitationCreationTransaction> BeginAsync(CreateInvitationInput input, string normalizedEmail, CancellationToken cancellationToken)
    {
        var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        return new InvitationCreationTransaction(db, transaction, timeProvider, input, normalizedEmail);
    }

    /// <inheritdoc />
    public async Task<PreparedInvitation> PrepareAsync(Guid organizationId, CancellationToken cancellationToken)
    {
        var invitationId = Guid.NewGuid();
        var messageId = Guid.NewGuid();
        var token = RandomNumberGenerator.GetBytes(32);
        try
        {
            var tokenHash = SHA256.HashData(token);
            var secret = await protector.ProtectAsync(organizationId, invitationId, messageId, token, cancellationToken);
            return new PreparedInvitation(invitationId, messageId, tokenHash, secret);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(token);
        }
    }
}

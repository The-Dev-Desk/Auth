using System.Security.Cryptography;
using Identity.Application.Features.Invitations.Create;
using Identity.Application.Features.Invitations.Resend;
using Identity.Application.Features.Invitations.Secrets;
using Identity.Infrastructure.Persistence.Database;
using Microsoft.EntityFrameworkCore;

namespace Identity.Infrastructure.Persistence.Invitations.Resend;

/// <summary>Starts resend transactions and protects replacement invitation credentials.</summary>
/// <param name="db">The authentication database context.</param>
/// <param name="protector">The invitation token protector.</param>
internal sealed class InvitationResendStore(IdentityDbContext db, IInvitationSecretProtector protector) : IInvitationResendStore
{
    /// <inheritdoc />
    public async Task<IInvitationResendTransaction> BeginAsync(InvitationResendInput input, CancellationToken cancellationToken) =>
        new InvitationResendTransaction(db, await db.Database.BeginTransactionAsync(cancellationToken), input);

    /// <inheritdoc />
    public async Task<PreparedInvitation> PrepareAsync(Guid organizationId, Guid invitationId, CancellationToken cancellationToken)
    {
        var messageId = Guid.NewGuid();
        var token = RandomNumberGenerator.GetBytes(32);
        try
        {
            var hash = SHA256.HashData(token);
            var secret = await protector.ProtectAsync(organizationId, invitationId, messageId, token, cancellationToken);
            return new PreparedInvitation(invitationId, messageId, hash, secret);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(token);
        }
    }
}

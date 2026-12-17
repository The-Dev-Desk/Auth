using Identity.Application.Features.Invitations.Accept;

namespace Identity.Application.Features.Organizations.Sso;

/// <summary>Reads registered identities and their currently active enterprise binding.</summary>
public interface IEnterpriseIdentityAccess
{
    /// <summary>Checks whether the exact issuer and subject are registered.</summary>
    Task<bool> IsRegisteredAsync(string issuer, string subject, CancellationToken cancellationToken);

    /// <summary>Finds an active connection for an active membership of the identity.</summary>
    Task<InvitationConnection?> FindActiveConnectionAsync(string issuer, string subject, string connectionName,
        CancellationToken cancellationToken);
}

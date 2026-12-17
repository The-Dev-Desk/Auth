using Identity.Application.Identity;

namespace Identity.Application.Features.Invitations.Accept;

/// <summary>Reads the active enterprise connection associated with an organization.</summary>
public interface IInvitationConnectionLookup
{
    /// <summary>Returns the active binding, or null when no enterprise connection is active.</summary>
    /// <param name="organizationId">The invitation's organization.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    Task<InvitationConnection?> FindAsync(Guid organizationId, CancellationToken cancellationToken);
}

/// <summary>Identifies the provider connection bound to an organization.</summary>
public sealed record InvitationConnection(string Id, string Name);

/// <summary>Checks an email against the provider's verified domains for a connection.</summary>
public interface IEnterpriseConnectionDomains
{
    /// <summary>Checks the current domains of the identified connection.</summary>
    Task<bool> IsEmailDomainAllowedAsync(InvitationConnection connection, string email, CancellationToken cancellationToken);
}

/// <summary>Checks an authenticated identity's connection against an invitation's organization.</summary>
/// <param name="connections">The source of active organization connections.</param>
/// <param name="domains">The provider's current verified connection domains.</param>
/// <param name="databaseConnection">The environment's trusted database connection.</param>
public sealed class InvitationConnectionPolicy(IInvitationConnectionLookup connections, IEnterpriseConnectionDomains domains, string databaseConnection)
{
    /// <summary>Returns the active enterprise connection for invitation sign-in guidance.</summary>
    /// <param name="organizationId">The invitation's organization.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    public async Task<string?> FindEnterpriseConnectionAsync(Guid organizationId, CancellationToken cancellationToken) =>
        (await connections.FindAsync(organizationId, cancellationToken))?.Name;

    /// <summary>Determines whether an identity can accept an invitation.</summary>
    /// <param name="profile">The provider-validated identity profile.</param>
    /// <param name="organizationId">The invitation's organization.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    public async Task<bool> IsAllowedAsync(IdentityProfile profile, Guid organizationId, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(databaseConnection))
            throw new InvalidOperationException("The trusted database connection must be configured.");
        if (string.IsNullOrWhiteSpace(profile.Connection))
            return false;
        if (string.Equals(profile.Connection, databaseConnection, StringComparison.Ordinal))
            return true;

        var connection = await connections.FindAsync(organizationId, cancellationToken);
        return connection is not null && string.Equals(profile.Connection, connection.Name, StringComparison.Ordinal) &&
            await domains.IsEmailDomainAllowedAsync(connection, profile.Email, cancellationToken);
    }
}

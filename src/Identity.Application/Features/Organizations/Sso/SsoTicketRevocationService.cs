namespace Identity.Application.Features.Organizations.Sso;

/// <summary>Requests revocation of encrypted setup tickets.</summary>
/// <param name="store">The store for recording provider acknowledgement.</param>
/// <param name="provider">The identity provider's ticket interface.</param>
/// <param name="protector">The protector used to decrypt stored ticket URLs.</param>
public sealed class SsoTicketRevocationService(ISsoSetupStore store, ISsoSetupProvider provider, ISsoTicketProtector protector)
{
    /// <summary>Requests revocation and records the provider acknowledgement.</summary>
    /// <param name="cancellationToken">A token for cancelling the operation.</param>
    /// <param name="stored">The encrypted ticket record to revoke.</param>
    /// <returns>A task representing the asynchronous operation.</returns>
    public async Task RevokeAsync(StoredSsoTicket stored, CancellationToken cancellationToken)
    {
        var ticket = await protector.UnprotectAsync(stored.OrganizationId, stored.ActorUserId, stored.Id, stored.Ticket, cancellationToken);
        await provider.RevokeAsync(stored.ProfileId, ticket, cancellationToken);
        await store.MarkRevocationRequestedAsync(stored.Id, cancellationToken);
    }
}

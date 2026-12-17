namespace Identity.Application.Features.Organizations.Sso;

/// <summary>Requests revocation of encrypted setup tickets.</summary>
public sealed class SsoTicketRevocationService(ISsoSetupStore store, ISsoSetupProvider provider, ISsoTicketProtector protector)
{
    /// <summary>Requests revocation and records the provider acknowledgement.</summary>
    public async Task RevokeAsync(StoredSsoTicket stored, CancellationToken cancellationToken)
    {
        var ticket = await protector.UnprotectAsync(stored.OrganizationId, stored.ActorUserId, stored.Id, stored.Ticket, cancellationToken);
        await provider.RevokeAsync(stored.ProfileId, ticket, cancellationToken);
        await store.MarkRevocationRequestedAsync(stored.Id, cancellationToken);
    }
}

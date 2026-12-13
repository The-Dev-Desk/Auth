namespace Identity.Application.Features.Organizations.Update;

/// <summary>Starts transactions for organization name and archive changes.</summary>
public interface IOrganizationUpdateStore
{
    /// <summary>Begins a transaction for an organization update.</summary>
    /// <param name="cancellationToken">A token for cancelling the operation.</param>
    /// <returns>The transaction used for authorization, reads, and persistence.</returns>
    Task<IOrganizationUpdateTransaction> BeginAsync(CancellationToken cancellationToken);
}

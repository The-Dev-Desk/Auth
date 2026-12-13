namespace Identity.Application.Features.Users.Update;

/// <summary>Starts transactions for tenant user updates.</summary>
public interface ITenantUserUpdateStore
{
    /// <summary>Begins a transaction for the update.</summary>
    /// <param name="cancellationToken">A token for cancelling the operation.</param>
    /// <returns>The transaction used for authorization, reads, and persistence.</returns>
    Task<ITenantUserUpdateTransaction> BeginAsync(CancellationToken cancellationToken);
}

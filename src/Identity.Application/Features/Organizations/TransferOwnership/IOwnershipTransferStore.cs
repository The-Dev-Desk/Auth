namespace Identity.Application.Features.Organizations.TransferOwnership;

/// <summary>Starts transactions for organization ownership transfers.</summary>
public interface IOwnershipTransferStore
{
    /// <summary>Begins an ownership transfer transaction.</summary>
    /// <param name="cancellationToken">A token for cancelling the operation.</param>
    /// <returns>The transaction used for consistent reads and the eventual transfer.</returns>
    Task<IOwnershipTransferTransaction> BeginAsync(CancellationToken cancellationToken);
}

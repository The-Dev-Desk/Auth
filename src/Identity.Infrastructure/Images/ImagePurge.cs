namespace Identity.Infrastructure.Images;

/// <summary>Reads and finalizes a durable image purge reservation.</summary>
internal interface IImagePurgeStore
{
    /// <summary>Gets the owner namespace governed by the reservation.</summary>
    ImageOwnerKind Kind { get; }

    /// <summary>Checks that the purge reservation still belongs to the operation.</summary>
    /// <param name="ownerId">The image owner.</param>
    /// <param name="operationId">The durable deletion operation.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>True when the reservation remains applicable.</returns>
    Task<bool> IsReservedAsync(Guid ownerId, Guid operationId, CancellationToken cancellationToken);

    /// <summary>Removes the SQL image slot while retaining the purge reservation.</summary>
    /// <param name="ownerId">The image owner.</param>
    /// <param name="operationId">The durable deletion operation.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>A task completed after SQL cleanup.</returns>
    Task CompleteAsync(Guid ownerId, Guid operationId, CancellationToken cancellationToken);
}

/// <summary>Clears a reserved image while holding its blob lease.</summary>
/// <param name="store">The durable purge reservation store.</param>
/// <param name="blobs">The private image blob store.</param>
internal sealed class ImagePurge(IImagePurgeStore store, ImageBlobStore blobs)
{
    /// <summary>Clears the blob and SQL slot while retaining the deletion reservation.</summary>
    /// <param name="ownerId">The image owner.</param>
    /// <param name="operationId">The durable deletion operation.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>True when the reservation was applied, or false if it is no longer applicable.</returns>
    internal async Task<bool> ClearAsync(Guid ownerId, Guid operationId, CancellationToken cancellationToken)
    {
        if (operationId == Guid.Empty)
            throw new ArgumentException("The purge operation identifier must be nonempty.", nameof(operationId));
        await using var lease = await blobs.AcquireAsync(store.Kind, ownerId, cancellationToken);
        if (!await store.IsReservedAsync(ownerId, operationId, cancellationToken))
            return false;
        await lease.ReplaceAsync([], cancellationToken);
        await store.CompleteAsync(ownerId, operationId, cancellationToken);
        return true;
    }
}

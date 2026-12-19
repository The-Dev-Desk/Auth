namespace Identity.Infrastructure.Images;

/// <summary>Reserves an eligible organization purge before clearing its image.</summary>
/// <param name="store">The organization's SQL purge reservation store.</param>
/// <param name="blobs">The private image blob store.</param>
internal sealed class OrganizationImagePurge(SqlImagePurgeStore store, ImageBlobStore blobs)
{
    /// <summary>Reserves the purge and clears the image while retaining its durable reservation.</summary>
    /// <param name="organizationId">The archived organization.</param>
    /// <param name="expectedVersion">The version observed by the purge caller.</param>
    /// <param name="operationId">The durable deletion operation.</param>
    /// <param name="now">The eligibility clock.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>False when ineligible; true when image cleanup succeeded.</returns>
    internal async Task<bool> PrepareAsync(Guid organizationId, long expectedVersion, Guid operationId, DateTimeOffset now,
        CancellationToken cancellationToken)
    {
        if (!await store.ReserveOrganizationAsync(organizationId, expectedVersion, operationId, now, cancellationToken))
            return false;
        if (!await new ImagePurge(store, blobs).ClearAsync(organizationId, operationId, cancellationToken))
            throw new InvalidOperationException("The organization image purge reservation is unavailable.");
        return true;
    }
}

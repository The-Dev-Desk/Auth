namespace Identity.Infrastructure.Images;

/// <summary>Checks an authenticated caller's current access to an image.</summary>
internal interface IImageAccessStore
{
    /// <summary>Checks authorization and image state without reading image bytes.</summary>
    /// <param name="issuer">The authenticated issuer.</param>
    /// <param name="subject">The authenticated subject.</param>
    /// <param name="kind">The image owner namespace.</param>
    /// <param name="organizationId">The organization for logo reads, otherwise null.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The current access state and owner identifier.</returns>
    Task<ImageAccessResult> CheckAsync(string issuer, string subject, ImageOwnerKind kind, Guid? organizationId,
        CancellationToken cancellationToken);
}

/// <summary>Describes a private image read.</summary>
/// <param name="Status">The image access state.</param>
/// <param name="Content">The normalized PNG bytes when available.</param>
internal sealed record ImageReadResult(ImageAccessStatus Status, byte[]? Content = null);

/// <summary>Reads private images under a blob lease and rechecks authorization around the read.</summary>
/// <param name="access">The SQL-backed authorization and image state check.</param>
/// <param name="blobs">The private image blob store.</param>
internal sealed class ImageReader(IImageAccessStore access, ImageBlobStore blobs)
{
    /// <summary>Reads an accessible image, failing closed if authorization or image state changes.</summary>
    /// <param name="issuer">The authenticated issuer.</param>
    /// <param name="subject">The authenticated subject.</param>
    /// <param name="kind">The image owner namespace.</param>
    /// <param name="organizationId">The organization for logo reads, otherwise null.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The current image access state and, when available, the image bytes.</returns>
    internal async Task<ImageReadResult> ReadAsync(string issuer, string subject, ImageOwnerKind kind, Guid? organizationId,
        CancellationToken cancellationToken)
    {
        var initial = await access.CheckAsync(issuer, subject, kind, organizationId, cancellationToken);
        if (initial.Status != ImageAccessStatus.Available)
            return new(initial.Status);
        var ownerId = initial.OwnerId ?? throw new InvalidOperationException("The available image has no owner.");
        await using var lease = await blobs.AcquireAsync(kind, ownerId, cancellationToken);
        var current = await access.CheckAsync(issuer, subject, kind, organizationId, cancellationToken);
        if (current.Status != ImageAccessStatus.Available)
            return new(current.Status);
        if (current.OwnerId != ownerId)
            return new(ImageAccessStatus.Inaccessible);
        var content = await lease.ReadAsync(cancellationToken);
        if (content.Length == 0)
            throw new InvalidDataException("The image slot is empty despite its available state.");
        current = await access.CheckAsync(issuer, subject, kind, organizationId, cancellationToken);
        if (current.Status != ImageAccessStatus.Available)
            return new(current.Status);
        return current.OwnerId == ownerId ? new(ImageAccessStatus.Available, content) : new(ImageAccessStatus.Inaccessible);
    }
}

using Identity.Application.Pagination;

namespace Identity.Application.Features.Invitations;

/// <summary>Reads tenant-scoped invitation metadata.</summary>
public interface IInvitationReader
{
    /// <summary>Reads a page of invitations for an organization.</summary>
    /// <param name="organizationId">The organization to query.</param>
    /// <param name="after">The continuation identifier, if any.</param>
    /// <param name="pageSize">The maximum number of invitations.</param>
    /// <param name="view">The invitation records to include.</param>
    /// <param name="email">An optional email substring to match, case-insensitively.</param>
    /// <param name="status">An optional effective invitation status to match.</param>
    /// <param name="cancellationToken">A token for cancelling the operation.</param>
    /// <returns>A page of invitation metadata.</returns>
    Task<TenantPage<InvitationMetadata>> ListAsync(Guid organizationId, Guid? after, int pageSize, InvitationListView view,
        string? email, string? status, CancellationToken cancellationToken);
}

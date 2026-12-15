using Identity.Api.Http;
using Identity.Application.Features.Invitations;
using Identity.Contracts.V1.Invitations;
using Identity.Contracts.V1.Pagination;

namespace Identity.Api.Features.Invitations;

/// <summary>Handles paginated reads of tenant invitations.</summary>
internal static class ListInvitationsEndpoint
{
    /// <summary>Lists the current tenant's invitations using cursor pagination.</summary>
    /// <param name="context">The current HTTP request context.</param>
    /// <param name="reader">The invitation reader.</param>
    /// <param name="cancellationToken">The token used to cancel the operation.</param>
    /// <returns>The page response or an invalid-pagination problem.</returns>
    internal static async Task<IResult> ListAsync(HttpContext context, IInvitationReader reader, CancellationToken cancellationToken)
    {
        context.Response.Headers.CacheControl = "no-store";

        if (!CursorPagination.TryParse(context, out var after, out var size))
            return ApiProblems.Create(400, "invalid-pagination", "Invalid pagination");

        var values = context.Request.Query["view"];
        var view = values.Count == 0 ? InvitationListView.All : values.Count == 1 ? values[0] switch
        {
            "pending" => InvitationListView.Pending,
            "history" => InvitationListView.History,
            _ => (InvitationListView?)null
        } : null;

        if (view is null)
            return ApiProblems.Create(400, "invalid-invitation-view", "Invalid invitation view");

        var page = await reader.ListAsync(TenantHttp.Tenant(context), after, size, view.Value, cancellationToken);
        return Results.Ok(new PageResponse<InvitationResponse>([.. page.Items.Select(InvitationResponseMapping.ToResponse)], CursorPagination.Encode(page.NextId)));
    }
}

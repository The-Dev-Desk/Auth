using System.Runtime.ExceptionServices;
using Identity.Application.Authorization;
using Identity.Application.Features.Invitations.Accept;
using Identity.Domain;

namespace Identity.Application.Features.Organizations.Sso;

/// <summary>Creates organization-scoped SSO setup tickets.</summary>
public sealed class SsoSetupService(ISsoSetupStore store, ISsoSetupProvider provider, ISsoTicketProtector protector,
    SsoTicketRevocationService revocation, SsoSetupSettings settings)
{
    /// <summary>Reads the current organization binding after authorization.</summary>
    public async Task<SsoSetupResult> GetAsync(string issuer, string subject, Guid organizationId, CancellationToken cancellationToken)
    {
        await using var transaction = await store.BeginAsync(cancellationToken);
        var actor = await transaction.FindActorAsync(issuer, subject, organizationId, cancellationToken);
        if (actor is null) return new(SsoSetupStatus.Inaccessible);
        if (!actor.Permissions.Contains(PermissionCodes.Tenant.OrganizationWrite, StringComparer.Ordinal))
            return new(SsoSetupStatus.Forbidden);
        var binding = await transaction.FindBindingAsync(organizationId, cancellationToken);
        if (binding?.IssuanceOperationId is not null && binding.Status != "disabled")
            return new(SsoSetupStatus.ProviderConflict);
        return new(binding?.Status switch
        {
            null => SsoSetupStatus.NotConfigured,
            "pending" => SsoSetupStatus.NotReady,
            "active" => SsoSetupStatus.Active,
            "disabled" => SsoSetupStatus.Disabled,
            _ => throw new InvalidOperationException("Unknown SSO binding status.")
        });
    }

    /// <summary>Starts or resumes setup after rechecking authorization under database locks.</summary>
    public async Task<SsoSetupResult> StartAsync(string issuer, string subject, Guid organizationId, string correlationId,
        CancellationToken cancellationToken)
    {
        SsoSetupBinding binding;
        SsoSetupActor initialActor;
        await using (var transaction = await store.BeginAsync(cancellationToken))
        {
            var actor = await transaction.FindActorAsync(issuer, subject, organizationId, cancellationToken);
            if (actor is null)
                return new(SsoSetupStatus.Inaccessible);
            if (!actor.Permissions.Contains(PermissionCodes.Tenant.OrganizationWrite, StringComparer.Ordinal))
                return new(SsoSetupStatus.Forbidden);
            initialActor = actor;
            binding = await transaction.GetOrReserveAsync(organizationId, cancellationToken);
            if (binding.Status == "disabled")
                return new(SsoSetupStatus.Disabled);
            if (binding.IssuanceOperationId is not null)
                return new(SsoSetupStatus.ProviderConflict);
            await transaction.CommitReservationAsync(organizationId, actor.UserId, correlationId, cancellationToken);
        }

        var foundId = await provider.FindConnectionIdAsync(binding.Name, cancellationToken);
        if (binding.Id is not null && !string.Equals(binding.Id, foundId, StringComparison.Ordinal))
            return new(SsoSetupStatus.ProviderConflict);

        var ticketId = Guid.NewGuid();
        await using (var issuance = await store.BeginAsync(cancellationToken))
        {
            var actor = await issuance.FindActorAsync(issuer, subject, organizationId, cancellationToken);
            if (actor is null) return new(SsoSetupStatus.Inaccessible);
            if (!actor.Permissions.Contains(PermissionCodes.Tenant.OrganizationWrite, StringComparer.Ordinal))
                return new(SsoSetupStatus.Forbidden);
            if (!initialActor.HasSameAuthorizationVersion(actor))
                return new(SsoSetupStatus.ProviderConflict);
            var current = await issuance.GetOrReserveAsync(organizationId, cancellationToken);
            if (current.Status == "disabled") return new(SsoSetupStatus.Disabled);
            if (current != binding || current.IssuanceOperationId is not null)
                return new(SsoSetupStatus.ProviderConflict);
            await issuance.CommitIssuanceAsync(organizationId, ticketId, cancellationToken);
            binding = binding with { Version = checked(binding.Version + 1) };
        }

        Uri ticket;
        try
        {
            ticket = foundId is null
                ? await provider.CreateAsync(settings.ProfileId, binding.Name, settings.ClientId, ticketId, cancellationToken)
                : await provider.CreateForExistingAsync(settings.ProfileId, foundId, ticketId, cancellationToken);
        }
        catch (SsoProviderException exception) when (exception.Failure == SsoProviderFailure.RateLimited)
        {
            await store.ClearRejectedIssuanceAsync(organizationId, ticketId, CancellationToken.None);
            throw;
        }
        var delivered = false;
        ProtectedSsoTicket? protectedTicket = null;
        try
        {
            protectedTicket = await protector.ProtectAsync(organizationId, initialActor.UserId, ticketId, ticket, cancellationToken);
            var lease = await store.TrackIssuedTicketAsync(new(ticketId, organizationId, initialActor.UserId, settings.ProfileId, protectedTicket),
                cancellationToken);
            await using (var completion = await store.BeginAsync(cancellationToken))
            {
                var currentActor = await completion.FindActorAsync(issuer, subject, organizationId, cancellationToken);
                if (currentActor is null)
                    return new(SsoSetupStatus.Inaccessible);
                if (!currentActor.Permissions.Contains(PermissionCodes.Tenant.OrganizationWrite, StringComparer.Ordinal))
                    return new(SsoSetupStatus.Forbidden);
                if (!initialActor.HasSameAuthorizationVersion(currentActor))
                    return new(SsoSetupStatus.ProviderConflict);
                var currentBinding = await completion.GetOrReserveAsync(organizationId, cancellationToken);
                if (currentBinding.Status == "disabled")
                    return new(SsoSetupStatus.Disabled);
                if (currentBinding.Version != binding.Version ||
                    currentBinding.IssuanceOperationId is not null ||
                    !string.Equals(currentBinding.Name, binding.Name, StringComparison.Ordinal) ||
                    (currentBinding.Id is not null && !string.Equals(currentBinding.Id, foundId, StringComparison.Ordinal)))
                    return new(SsoSetupStatus.ProviderConflict);
                if (!await completion.CompleteAsync(organizationId, currentActor.UserId, foundId, ticketId,
                    lease, correlationId, cancellationToken))
                    return new(SsoSetupStatus.ProviderConflict);
            }
            delivered = true;
            return new(SsoSetupStatus.Created, ticket);
        }
        finally
        {
            if (!delivered)
            {
                Exception? queueFailure = null;
                try
                {
                    if (protectedTicket is not null)
                        await store.QueueUnreturnedTicketAsync(new(ticketId, organizationId, initialActor.UserId, settings.ProfileId, protectedTicket),
                            CancellationToken.None);
                }
                catch (Exception exception)
                {
                    queueFailure = exception;
                }
                try
                {
                    await provider.RevokeAsync(settings.ProfileId, ticket, CancellationToken.None);
                }
                catch (Exception exception) when (queueFailure is not null)
                {
                    throw new AggregateException("Unable to queue or revoke the undelivered setup ticket.", queueFailure, exception);
                }
                if (queueFailure is not null)
                    ExceptionDispatchInfo.Capture(queueFailure).Throw();
                if (protectedTicket is not null)
                    await store.MarkRevocationRequestedAsync(ticketId, CancellationToken.None);
            }
        }
    }

    /// <summary>Checks the provider and activates the same unchanged organization binding.</summary>
    public async Task<SsoSetupResult> ActivateAsync(string issuer, string subject, Guid organizationId, string correlationId,
        CancellationToken cancellationToken)
    {
        SsoSetupBinding? binding;
        SsoSetupActor initialActor;
        await using (var transaction = await store.BeginAsync(cancellationToken))
        {
            var actor = await transaction.FindActorAsync(issuer, subject, organizationId, cancellationToken);
            if (actor is null) return new(SsoSetupStatus.Inaccessible);
            if (!actor.Permissions.Contains(PermissionCodes.Tenant.OrganizationWrite, StringComparer.Ordinal))
                return new(SsoSetupStatus.Forbidden);
            initialActor = actor;
            binding = await transaction.FindBindingAsync(organizationId, cancellationToken);
        }
        if (binding is null) return new(SsoSetupStatus.NotConfigured);
        if (binding.Status == "disabled") return new(SsoSetupStatus.Disabled);
        if (binding.IssuanceOperationId is not null) return new(SsoSetupStatus.ProviderConflict);
        var connectionId = await provider.FindConnectionIdAsync(binding.Name, cancellationToken);
        if (connectionId is null) return new(SsoSetupStatus.NotReady);
        if (binding.Id is not null && !string.Equals(binding.Id, connectionId, StringComparison.Ordinal))
            return new(SsoSetupStatus.ProviderConflict);
        if (!await provider.IsReadyAsync(new(connectionId, binding.Name), settings.ClientId, cancellationToken))
            return new(SsoSetupStatus.NotReady);

        await using var completion = await store.BeginAsync(cancellationToken);
        var currentActor = await completion.FindActorAsync(issuer, subject, organizationId, cancellationToken);
        if (currentActor is null) return new(SsoSetupStatus.Inaccessible);
        if (!currentActor.Permissions.Contains(PermissionCodes.Tenant.OrganizationWrite, StringComparer.Ordinal))
            return new(SsoSetupStatus.Forbidden);
        if (!initialActor.HasSameAuthorizationVersion(currentActor))
            return new(SsoSetupStatus.ProviderConflict);
        var current = await completion.FindBindingAsync(organizationId, cancellationToken);
        if (current != binding) return new(SsoSetupStatus.ProviderConflict);
        await completion.ActivateAsync(organizationId, currentActor.UserId, connectionId, correlationId, cancellationToken);
        return new(SsoSetupStatus.Active);
    }

    /// <summary>Disables application access through the organization's connection.</summary>
    public async Task<SsoSetupResult> DisableAsync(string issuer, string subject, Guid organizationId, string correlationId,
        CancellationToken cancellationToken)
    {
        await using (var transaction = await store.BeginAsync(cancellationToken))
        {
            var actor = await transaction.FindActorAsync(issuer, subject, organizationId, cancellationToken);
            if (actor is null) return new(SsoSetupStatus.Inaccessible);
            if (!actor.Permissions.Contains(PermissionCodes.Tenant.OrganizationWrite, StringComparer.Ordinal))
                return new(SsoSetupStatus.Forbidden);
            if (await transaction.FindBindingAsync(organizationId, cancellationToken) is null)
                return new(SsoSetupStatus.NotConfigured);
            await transaction.DisableAsync(organizationId, actor.UserId, correlationId, cancellationToken);
        }
        foreach (var stored in await store.FindUnrevokedTicketsAsync(organizationId, cancellationToken))
        {
            await revocation.RevokeAsync(stored, cancellationToken);
        }
        return new(SsoSetupStatus.Disabled);
    }
}

/// <summary>Configuration for the self-service setup flow.</summary>
public sealed record SsoSetupSettings(string ProfileId, string ClientId);

/// <summary>Identifies the existing or reserved connection for an organization.</summary>
public sealed record SsoSetupBinding(string Name, string? Id, string Status, long Version = 0, Guid? IssuanceOperationId = null);

/// <summary>Identifies an administrator and the versioned authorization state used for setup.</summary>
public sealed record SsoSetupActor(Guid UserId, IReadOnlyList<string> Permissions, Guid MembershipId,
    long MembershipVersion, long OrganizationVersion)
{
    /// <summary>Checks that no membership or organization mutation occurred during a provider request.</summary>
    public bool HasSameAuthorizationVersion(SsoSetupActor other) =>
        UserId == other.UserId && MembershipId == other.MembershipId &&
        MembershipVersion == other.MembershipVersion && OrganizationVersion == other.OrganizationVersion;
}

/// <summary>Identifies a protected ticket that has not had a revocation request acknowledged.</summary>
public sealed record StoredSsoTicket(Guid Id, Guid OrganizationId, Guid ActorUserId, string ProfileId, ProtectedSsoTicket Ticket);

/// <summary>Result of requesting a setup ticket.</summary>
public sealed record SsoSetupResult(SsoSetupStatus Status, Uri? Ticket = null);

/// <summary>Possible setup ticket outcomes.</summary>
public enum SsoSetupStatus
{
    /// <summary>A setup ticket was created.</summary>
    Created,
    /// <summary>The organization is inaccessible.</summary>
    Inaccessible,
    /// <summary>The actor lacks permission.</summary>
    Forbidden,
    /// <summary>The organization's SSO is disabled.</summary>
    Disabled,
    /// <summary>The provider connection no longer matches the binding.</summary>
    ProviderConflict,
    /// <summary>No connection has been reserved.</summary>
    NotConfigured,
    /// <summary>Setup or provider verification is not complete.</summary>
    NotReady,
    /// <summary>The connection is active for this organization.</summary>
    Active
}

/// <summary>Describes a provider rejection of a setup ticket request.</summary>
public enum SsoProviderFailure
{
    /// <summary>The provider rejected the request.</summary>
    Rejected,
    /// <summary>The connection conflicts with an existing connection.</summary>
    Conflict,
    /// <summary>The provider rate-limited the request.</summary>
    RateLimited
}

/// <summary>Indicates that the provider rejected a setup ticket request.</summary>
public sealed class SsoProviderException(SsoProviderFailure failure) : Exception("The identity provider rejected the setup request.")
{
    /// <summary>Gets the sanitized provider failure category.</summary>
    public SsoProviderFailure Failure { get; } = failure;
}

/// <summary>Provides setup tickets and exact-name connection discovery.</summary>
public interface ISsoSetupProvider
{
    /// <summary>Finds the provider identifier of a reserved connection.</summary>
    Task<string?> FindConnectionIdAsync(string connectionName, CancellationToken cancellationToken);
    /// <summary>Creates a ticket for a new connection.</summary>
    Task<Uri> CreateAsync(string profileId, string connectionName, string enabledClientId, Guid operationId, CancellationToken cancellationToken);
    /// <summary>Creates a ticket for an existing connection.</summary>
    Task<Uri> CreateForExistingAsync(string profileId, string connectionId, Guid operationId, CancellationToken cancellationToken);
    /// <summary>Requests asynchronous revocation of a setup ticket and any associated session.</summary>
    Task RevokeAsync(string profileId, Uri ticket, CancellationToken cancellationToken);
    /// <summary>Checks the connection's verified domains and enabled client.</summary>
    Task<bool> IsReadyAsync(InvitationConnection connection, string clientId, CancellationToken cancellationToken);
}

/// <summary>Starts a transaction for organization-scoped setup.</summary>
public interface ISsoSetupStore
{
    /// <summary>Begins a transaction.</summary>
    Task<ISsoSetupTransaction> BeginAsync(CancellationToken cancellationToken);
    /// <summary>Tracks a newly issued ticket with a temporary delivery lease.</summary>
    Task<DateTimeOffset> TrackIssuedTicketAsync(StoredSsoTicket ticket, CancellationToken cancellationToken);
    /// <summary>Durably queues an undelivered ticket for revocation.</summary>
    Task QueueUnreturnedTicketAsync(StoredSsoTicket ticket, CancellationToken cancellationToken);
    /// <summary>Clears the matching issuance fence after a confirmed provider rejection.</summary>
    Task ClearRejectedIssuanceAsync(Guid organizationId, Guid operationId, CancellationToken cancellationToken);
    /// <summary>Removes a bounded batch of tickets beyond the provider's maximum usable lifetime.</summary>
    Task DeleteExpiredTicketsAsync(int maximumCount, CancellationToken cancellationToken);
    /// <summary>Returns encrypted tickets that still require revocation.</summary>
    Task<IReadOnlyList<StoredSsoTicket>> FindUnrevokedTicketsAsync(Guid organizationId, CancellationToken cancellationToken);
    /// <summary>Returns tickets due for revocation after access loss or a prior revocation request.</summary>
    Task<IReadOnlyList<StoredSsoTicket>> FindRevocationCandidatesAsync(int limit, CancellationToken cancellationToken);
    /// <summary>Claims a ticket for a bounded recovery attempt.</summary>
    Task<bool> ClaimRevocationAttemptAsync(Guid ticketId, CancellationToken cancellationToken);
    /// <summary>Records the latest provider acknowledgement of a revocation request.</summary>
    Task MarkRevocationRequestedAsync(Guid ticketId, CancellationToken cancellationToken);
}

/// <summary>Locks authorization and the organization binding during database updates.</summary>
public interface ISsoSetupTransaction : IAsyncDisposable
{
    /// <summary>Locks and resolves the acting tenant member.</summary>
    Task<SsoSetupActor?> FindActorAsync(string issuer, string subject, Guid organizationId, CancellationToken cancellationToken);
    /// <summary>Gets or reserves the unique connection name.</summary>
    Task<SsoSetupBinding> GetOrReserveAsync(Guid organizationId, CancellationToken cancellationToken);
    /// <summary>Reads the locked binding without creating one.</summary>
    Task<SsoSetupBinding?> FindBindingAsync(Guid organizationId, CancellationToken cancellationToken);
    /// <summary>Commits the reserved binding before calling the provider.</summary>
    Task CommitReservationAsync(Guid organizationId, Guid actorUserId, string correlationId, CancellationToken cancellationToken);
    /// <summary>Commits an issuance fence before contacting the provider.</summary>
    Task CommitIssuanceAsync(Guid organizationId, Guid operationId, CancellationToken cancellationToken);
    /// <summary>Persists the binding and audit event and commits the transaction.</summary>
    Task<bool> CompleteAsync(Guid organizationId, Guid actorUserId, string? connectionId, Guid ticketId,
        DateTimeOffset lease, string correlationId, CancellationToken cancellationToken);
    /// <summary>Activates and audits a provider-verified binding.</summary>
    Task ActivateAsync(Guid organizationId, Guid actorUserId, string connectionId, string correlationId, CancellationToken cancellationToken);
    /// <summary>Disables and audits a binding.</summary>
    Task DisableAsync(Guid organizationId, Guid actorUserId, string correlationId, CancellationToken cancellationToken);
}

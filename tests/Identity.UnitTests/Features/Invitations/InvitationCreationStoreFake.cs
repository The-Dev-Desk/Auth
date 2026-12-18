using Identity.Application.Authorization;
using Identity.Application.Features.Invitations;
using Identity.Application.Features.Invitations.Create;
using Identity.Domain;

namespace Identity.UnitTests.Features.Invitations;

/// <summary>Records invitation creation calls for service tests.</summary>
internal sealed class InvitationCreationStoreFake : IInvitationCreationStore, IInvitationCreationTransaction
{
    /// <summary>Gets the number of transaction requests.</summary>
    public int Calls { get; private set; }
    /// <summary>Gets or sets the exception thrown synchronously when beginning a transaction.</summary>
    public Exception? SynchronousError { get; set; }
    /// <summary>Gets or sets the exception returned by a failed transaction task.</summary>
    public Exception? AsynchronousError { get; set; }
    /// <summary>Gets the cancellation token from the last transaction request.</summary>
    public CancellationToken CancellationToken { get; private set; }
    /// <summary>Gets the input from the last transaction request.</summary>
    public CreateInvitationInput? Input { get; private set; }
    /// <summary>Gets the normalized email from the last transaction request.</summary>
    public string? NormalizedEmail { get; private set; }

    /// <inheritdoc />
    public Task<IInvitationCreationTransaction> BeginAsync(CreateInvitationInput input, string normalizedEmail, CancellationToken cancellationToken)
    {
        Calls++;
        CancellationToken = cancellationToken;
        Input = input;
        NormalizedEmail = normalizedEmail;
        if (SynchronousError is not null) throw SynchronousError;
        return AsynchronousError is null
            ? Task.FromResult<IInvitationCreationTransaction>(this)
            : Task.FromException<IInvitationCreationTransaction>(AsynchronousError);
    }

    /// <inheritdoc />
    public Task<PreparedInvitation> PrepareAsync(Guid organizationId, CancellationToken cancellationToken) => throw new InvalidOperationException("Unexpected key request.");
    /// <inheritdoc />
    public Task<TenantActor?> FindActorAsync(CancellationToken cancellationToken) =>
        Task.FromResult<TenantActor?>(new TenantActor(Guid.NewGuid(), [.. DefaultRolePermissions.Catalog[RoleCodes.Owner]]));
    /// <inheritdoc />
    public Task<IReadOnlyList<string>> ReadRolePermissionsAsync(CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<string>>([.. DefaultRolePermissions.Catalog[RoleCodes.Member]]);
    /// <inheritdoc />
    public Task<InvitationCreationResult?> FindExistingAsync(CancellationToken cancellationToken) =>
        Task.FromResult<InvitationCreationResult?>(new(InvitationCreationStatus.Replayed,
            new InvitationMetadata(Guid.NewGuid(), Input!.Email, Input.Role, Input.ExpiresAt, "pending", 0)));
    /// <inheritdoc />
    public Task<bool> IsActiveMemberAsync(CancellationToken cancellationToken) => throw new InvalidOperationException("Unexpected member check.");
    /// <inheritdoc />
    public Task<bool> ExpireAndCheckPendingAsync(CancellationToken cancellationToken) => throw new InvalidOperationException("Unexpected pending check.");
    /// <inheritdoc />
    public Task<InvitationCreationResult> CompleteAsync(Guid actorUserId, PreparedInvitation material, CancellationToken cancellationToken) =>
        throw new InvalidOperationException("Unexpected creation.");
    /// <inheritdoc />
    public ValueTask DisposeAsync() => ValueTask.CompletedTask;
}

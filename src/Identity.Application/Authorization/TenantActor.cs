namespace Identity.Application.Authorization;

/// <summary>Contains a locked tenant actor's identity and current permission grants.</summary>
/// <param name="UserId">The actor's user identifier.</param>
/// <param name="Permissions">The actor's current permission codes.</param>
public sealed record TenantActor(Guid UserId, IReadOnlyList<string> Permissions);

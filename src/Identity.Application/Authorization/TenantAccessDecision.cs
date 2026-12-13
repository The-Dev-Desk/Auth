namespace Identity.Application.Authorization;

/// <summary>Contains a tenant authorization decision and its MFA requirement.</summary>
/// <param name="Decision">The result of the tenant authorization check.</param>
/// <param name="RequiresMfa">Whether access requires recent strong authentication.</param>
public sealed record TenantAccessDecision(TenantAuthorizationDecision Decision, bool RequiresMfa);

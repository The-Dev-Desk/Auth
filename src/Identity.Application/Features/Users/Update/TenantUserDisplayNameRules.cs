namespace Identity.Application.Features.Users.Update;

/// <summary>Defines validation for a tenant user display-name update.</summary>
public static class TenantUserDisplayNameRules
{
    /// <summary>Determines whether the requested display name is valid.</summary>
    /// <param name="displayName">The proposed display name.</param>
    /// <returns>Whether the display name meets the validation rules.</returns>
    public static bool IsValid(string? displayName) =>
        !string.IsNullOrWhiteSpace(displayName) && displayName.Trim().Length <= 200 && !displayName.Any(char.IsControl);
}

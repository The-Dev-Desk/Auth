namespace Identity.Domain.Organizations;

/// <summary>Defines the validation rules for an organization name.</summary>
public static class OrganizationNameRules
{
    /// <summary>Determines whether an organization name is valid.</summary>
    /// <param name="name">The name to validate.</param>
    /// <returns>Whether the name is valid.</returns>
    public static bool IsValid(string? name) =>
        !string.IsNullOrWhiteSpace(name) && name.Trim().Length <= 200 && !name.Any(char.IsControl);
}

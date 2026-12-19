namespace Identity.Domain.Organizations;

/// <summary>Validates optional organization descriptions.</summary>
public static class OrganizationDescriptionRules
{
    /// <summary>The maximum number of UTF-16 code units in a description.</summary>
    public const int MaximumLength = 1000;

    /// <summary>Checks an optional description, allowing line breaks and tabs.</summary>
    /// <param name="value">The description to validate.</param>
    /// <returns>Whether the description is valid.</returns>
    public static bool IsValid(string? value) =>
        value is null || (value.Length <= MaximumLength &&
            value.All(character => !char.IsControl(character) || character is '\r' or '\n' or '\t'));
}

namespace Identity.Domain;

/// <summary>Defines the fixed tenant role codes.</summary>
public static class RoleCodes
{
    /// <summary>The designated organization owner role.</summary>
    public const string Owner = "Owner";

    /// <summary>The organization administrator role.</summary>
    public const string Admin = "Admin";

    /// <summary>The organization manager role.</summary>
    public const string Manager = "Manager";

    /// <summary>The organization user role.</summary>
    public const string User = "User";

    /// <summary>The organization read-only role.</summary>
    public const string ReadOnly = "ReadOnly";
}

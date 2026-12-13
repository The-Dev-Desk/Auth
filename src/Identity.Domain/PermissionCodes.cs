namespace Identity.Domain;

/// <summary>Defines permission codes used by the domain.</summary>
public static class PermissionCodes
{
    /// <summary>Defines the fixed tenant permission codes.</summary>
    public static class Tenant
    {
        /// <summary>Allows reading organization details.</summary>
        public const string OrganizationRead = "organization.read";

        /// <summary>Allows permitted organization changes.</summary>
        public const string OrganizationWrite = "organization.write";

        /// <summary>Allows reading tenant user details.</summary>
        public const string UserRead = "user.read";

        /// <summary>Allows permitted tenant user updates.</summary>
        public const string UserWrite = "user.write";

        /// <summary>Allows permitted removal of a user's tenant membership.</summary>
        public const string UserDelete = "user.delete";

        /// <summary>Allows reading organization memberships.</summary>
        public const string MembershipRead = "membership.read";

        /// <summary>Allows permitted membership changes other than removal.</summary>
        public const string MembershipWrite = "membership.write";

        /// <summary>Allows reading invitations.</summary>
        public const string InvitationRead = "invitation.read";

        /// <summary>Allows permitted invitation changes.</summary>
        public const string InvitationWrite = "invitation.write";

        /// <summary>Allows reading tenant audit records.</summary>
        public const string AuditRead = "audit.read";
    }
}

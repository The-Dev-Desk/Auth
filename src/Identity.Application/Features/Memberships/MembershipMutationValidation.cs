using Identity.Application.Validation;

namespace Identity.Application.Features.Memberships;

/// <summary>Validates identifiers used by membership mutation requests.</summary>
internal static class MembershipMutationValidation
{
    /// <summary>Validates the caller identity and target identifiers.</summary>
    /// <param name="issuer">The identity issuer.</param>
    /// <param name="subject">The identity subject.</param>
    /// <param name="organizationId">The target organization identifier.</param>
    /// <param name="membershipId">The target membership identifier.</param>
    internal static void ValidateIdentityAndTarget(string issuer, string subject, Guid organizationId, Guid membershipId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(issuer);
        ArgumentException.ThrowIfNullOrWhiteSpace(subject);

        if (organizationId == Guid.Empty)
            throw new ArgumentException("The organization ID must not be empty.", nameof(organizationId));

        if (membershipId == Guid.Empty)
            throw new ArgumentException("The membership ID must not be empty.", nameof(membershipId));
    }

    /// <summary>Validates a membership version and correlation identifier.</summary>
    /// <param name="expectedVersion">The expected membership version.</param>
    /// <param name="correlationId">The request correlation identifier.</param>
    internal static void ValidateVersionAndCorrelation(long expectedVersion, string correlationId)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(expectedVersion);
        RequestIdentifierValidation.ValidateCorrelationId(correlationId);
    }
}

using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Identity.Application.Features.Onboarding;
using Identity.Application.Features.Organizations.Create;
using Identity.Infrastructure.Persistence.Database;
using Identity.Infrastructure.Persistence.Entities;
using Identity.Infrastructure.Persistence.Idempotency;
using Microsoft.EntityFrameworkCore;

namespace Identity.Infrastructure.Persistence.Organizations.Create;

/// <summary>Reads and validates recoverable creation attempts while the core lock is held.</summary>
internal static class OrganizationCreationAttempts
{
    /// <summary>The reserved prefix identifying recoverable creation requests.</summary>
    internal const string Prefix = "organization-attempt.";
    private const string AttemptOperation = "organizations.attempt.v1";
    private const string ClosedOperation = "organizations.attempt.closed.v1";
    private const string OnboardingOperation = "onboarding.organizations.v1";
    private const string CreationOperation = "organizations.create.v1";

    /// <summary>Checks whether an attempt has already been closed.</summary>
    /// <param name="db">The identity database.</param>
    /// <param name="principal">The principal hash.</param>
    /// <param name="key">The attempt key.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>Whether a closure marker exists.</returns>
    internal static async Task<bool> IsClosedAsync(IdentityDbContext db, byte[] principal, string key,
        CancellationToken cancellationToken) =>
        await IdempotencyRecords.FindAsync(db, principal, ClosedOperation, key, cancellationToken) is not null;

    /// <summary>Finds an unclosed and unexpired attempt for the principal.</summary>
    /// <param name="db">The identity database.</param>
    /// <param name="principal">The principal hash.</param>
    /// <param name="now">The current time.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The attempt, or null.</returns>
    internal static async Task<OrganizationCreationAttempt?> FindAsync(
        IdentityDbContext db, byte[] principal, DateTimeOffset now, CancellationToken cancellationToken)
    {
        var record = await db.IdempotencyRecords.AsNoTracking()
            .Where(x => x.PrincipalHash == principal && x.Operation == AttemptOperation && x.ExpiresAt > now &&
                !db.IdempotencyRecords.Any(closed => closed.PrincipalHash == principal &&
                    closed.Operation == ClosedOperation && closed.Key == x.Key))
            .OrderByDescending(x => x.ExpiresAt).FirstOrDefaultAsync(cancellationToken);
        if (record is null)
            return null;

        var attempt = IdempotencyRecords.ReadResponse<OrganizationCreationAttempt>(record, "Invalid organization attempt.");
        var operation = attempt.Onboarding ? OnboardingOperation : CreationOperation;
        var result = await IdempotencyRecords.FindAsync(db, principal, operation, record.Key, cancellationToken);
        if (result is null)
            return attempt;

        var organizationId = attempt.Onboarding
            ? IdempotencyRecords.ReadResponse<OnboardingResult>(result, "Invalid onboarding result.").OrganizationId
            : IdempotencyRecords.ReadResponse<CreatedOrganization>(result, "Invalid organization result.").OrganizationId;
        return attempt with { OrganizationId = organizationId };
    }

    /// <summary>Validates an attempt-backed submission and returns its retention deadline.</summary>
    /// <param name="db">The identity database.</param>
    /// <param name="principal">The principal hash.</param>
    /// <param name="key">The submitted idempotency key.</param>
    /// <param name="name">The requested organization name.</param>
    /// <param name="description">The requested organization description.</param>
    /// <param name="onboarding">Whether this is initial onboarding.</param>
    /// <param name="now">The current time.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The attempt expiry, or null for a direct idempotent request without an attempt.</returns>
    internal static async Task<DateTimeOffset?> ValidateAsync(IdentityDbContext db, byte[] principal, string key,
        string name, string? description, bool onboarding, DateTimeOffset now, CancellationToken cancellationToken)
    {
        if (!key.StartsWith(Prefix, StringComparison.Ordinal))
            return null;

        var attempt = await FindAsync(db, principal, now, cancellationToken);
        if (attempt is null || attempt.Key != key || attempt.Onboarding != onboarding ||
            attempt.OrganizationName != name || attempt.Description != description)
            throw new OrganizationCreationAttemptException();

        return attempt.ExpiresAt;
    }

    /// <summary>Hashes creation input while preserving hashes for legacy requests without a description.</summary>
    /// <param name="name">The normalized organization name.</param>
    /// <param name="description">The normalized description, if provided.</param>
    /// <returns>The request hash.</returns>
    internal static byte[] HashRequest(string name, string? description) =>
        SHA256.HashData(description is null
            ? Encoding.UTF8.GetBytes(name)
            : Encoding.UTF8.GetBytes("\0" + JsonSerializer.Serialize(new[] { name, description })));

    /// <summary>Creates an immutable attempt record.</summary>
    /// <param name="principal">The principal hash.</param>
    /// <param name="attempt">The attempt to persist.</param>
    /// <param name="now">The current time.</param>
    /// <returns>The record to insert.</returns>
    internal static IdempotencyRecord Create(byte[] principal, OrganizationCreationAttempt attempt, DateTimeOffset now)
    {
        var record = IdempotencyRecords.Create(principal, AttemptOperation, attempt.Key,
            SHA256.HashData(Encoding.UTF8.GetBytes(attempt.OrganizationName)), attempt, now);
        record.ExpiresAt = attempt.ExpiresAt;
        return record;
    }

    /// <summary>Creates an immutable closure marker for an attempt.</summary>
    /// <param name="principal">The principal hash.</param>
    /// <param name="attempt">The attempt being closed.</param>
    /// <param name="now">The current time.</param>
    /// <returns>The closure marker.</returns>
    internal static IdempotencyRecord Close(byte[] principal, OrganizationCreationAttempt attempt, DateTimeOffset now)
    {
        var record = IdempotencyRecords.Create(principal, ClosedOperation, attempt.Key,
            SHA256.HashData(Encoding.UTF8.GetBytes(attempt.OrganizationName)), attempt, now);
        record.ExpiresAt = attempt.ExpiresAt;
        return record;
    }
}

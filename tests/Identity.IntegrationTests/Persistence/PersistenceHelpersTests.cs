using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Identity.Application.Features.Invitations;
using Identity.Application.Features.Invitations.Create;
using Identity.Application.Features.Onboarding;
using Identity.Application.Features.Organizations.Create;
using Identity.Infrastructure.Persistence.Auditing;
using Identity.Infrastructure.Persistence.Entities;
using Identity.Infrastructure.Persistence.Idempotency;
using Xunit;

namespace Identity.IntegrationTests.Persistence;

/// <summary>Tests serialization, hashing, replay, and audit-record persistence helpers.</summary>
public sealed class PersistenceHelpersTests
{
    /// <summary>Preserves idempotency hashes, replay JSON, and expiration when creating a record.</summary>
    [Fact]
    public void IdempotencyRecordPreservesHashReplayJsonAndExpiration()
    {
        var principalHash = SHA256.HashData("principal"u8);
        var requestHash = IdempotencyRecords.HashJsonRequest(new { normalizedEmail = "USER@EXAMPLE.INVALID", role = "Admin" });
        var expectedHash = SHA256.HashData(Encoding.UTF8.GetBytes("{\"normalizedEmail\":\"USER@EXAMPLE.INVALID\",\"role\":\"Admin\"}"));
        var now = new DateTimeOffset(2026, 12, 12, 12, 0, 0, TimeSpan.Zero);
        var response = new InvitationMetadata(Guid.NewGuid(), "user@example.invalid", "Admin", now.AddDays(2), "pending", 0);

        var record = IdempotencyRecords.Create(principalHash, "operation", "key", requestHash, response, now);

        Assert.NotEqual(Guid.Empty, record.Id);
        Assert.Equal(principalHash, record.PrincipalHash);
        Assert.Equal(expectedHash, record.RequestHash);
        Assert.Equal("operation", record.Operation);
        Assert.Equal("key", record.Key);
        Assert.Equal(now.AddHours(24), record.ExpiresAt);
        Assert.Equal(response, IdempotencyRecords.ReadResponse<InvitationMetadata>(record, "invalid"));
        Assert.True(IdempotencyRecords.MatchesRequest(record, expectedHash));
        Assert.False(IdempotencyRecords.MatchesRequest(record, SHA256.HashData("different"u8)));
        Assert.False(IdempotencyRecords.MatchesRequest(record, [1]));
        using var json = JsonDocument.Parse(record.ResponseJson);
        Assert.Equal(response.Id, json.RootElement.GetProperty("id").GetGuid());
        Assert.Equal(response.Email, json.RootElement.GetProperty("email").GetString());
    }

    /// <summary>Rejects null and malformed stored responses instead of treating them as successful replays.</summary>
    [Fact]
    public void InvalidStoredResponsesAreNotTreatedAsSuccessfulReplays()
    {
        var record = new IdempotencyRecord { ResponseJson = "null" };
        var exception = Assert.Throws<InvalidOperationException>(() => IdempotencyRecords.ReadResponse<InvitationMetadata>(record, "invalid response"));
        Assert.Equal("invalid response", exception.Message);

        record.ResponseJson = "not-json";
        Assert.Throws<JsonException>(() => IdempotencyRecords.ReadResponse<InvitationMetadata>(record, "invalid response"));
    }

    /// <summary>Preserves the serialized JSON shape for onboarding and organization creation results.</summary>
    [Fact]
    public void OnboardingAndOrganizationResultsRetainReplayJsonShape()
    {
        var user = Guid.Parse("d8bc83ae-a55e-4824-8c43-86aecfef1983");
        var organization = Guid.Parse("8809ef38-c43e-4e51-95be-4b6686900a8d");
        var membership = Guid.Parse("7a6dd8ab-ebf6-4b43-844f-2a06bd643b06");
        var onboarding = new OnboardingResult(user, organization, membership);
        var created = new CreatedOrganization(organization, membership, 0);
        var now = DateTimeOffset.UtcNow;
        var onboardingRecord = IdempotencyRecords.Create(new byte[32], "onboarding", "key", new byte[32], onboarding, now);
        var organizationRecord = IdempotencyRecords.Create(new byte[32], "organization", "key", new byte[32], created, now);

        Assert.Equal($"{{\"userId\":\"{user:D}\",\"organizationId\":\"{organization:D}\",\"membershipId\":\"{membership:D}\"}}", onboardingRecord.ResponseJson);
        Assert.Equal($"{{\"organizationId\":\"{organization:D}\",\"membershipId\":\"{membership:D}\",\"version\":0}}", organizationRecord.ResponseJson);
        Assert.Equal(onboarding, IdempotencyRecords.ReadResponse<OnboardingResult>(onboardingRecord, "invalid"));
        Assert.Equal(created, IdempotencyRecords.ReadResponse<CreatedOrganization>(organizationRecord, "invalid"));
    }

    /// <summary>Preserves actor, target, state, and correlation data in user and system audit records.</summary>
    [Fact]
    public void AuditFactoriesPreserveActorTargetStateAndCorrelation()
    {
        var organizationId = Guid.NewGuid();
        var actorId = Guid.NewGuid();
        var targetId = Guid.NewGuid();
        var occurredAt = new DateTimeOffset(2026, 12, 12, 12, 0, 0, TimeSpan.Zero);
        var before = AuditRecords.Serialize(new { OwnerUserId = actorId });
        var after = AuditRecords.Serialize(new { OwnerUserId = targetId });

        var user = AuditRecords.ForUser(organizationId, actorId, "organization.ownership_transferred", "organization", targetId,
            occurredAt, "correlation", reason: "approved", beforeJson: before, afterJson: after);
        var system = AuditRecords.ForSystem(organizationId, "maintenance", "invitation.expired", "invitation", targetId, occurredAt, "maintenance");
        var userWithoutDetails = AuditRecords.ForUser(null, actorId, "user.created", "user", targetId, occurredAt, "correlation");

        Assert.NotEqual(Guid.Empty, user.Id);
        Assert.Equal(organizationId, user.OrganizationId);
        Assert.Equal("user", user.ActorType);
        Assert.Equal(actorId.ToString(), user.ActorId);
        Assert.Equal("organization.ownership_transferred", user.Action);
        Assert.Equal("organization", user.TargetType);
        Assert.Equal(targetId.ToString(), user.TargetId);
        Assert.Equal(occurredAt, user.OccurredAt);
        Assert.Equal("correlation", user.CorrelationId);
        Assert.Equal("approved", user.Reason);
        Assert.Equal(before, user.BeforeJson);
        Assert.Equal(after, user.AfterJson);
        using var json = JsonDocument.Parse(before);
        Assert.Equal(actorId, json.RootElement.GetProperty("ownerUserId").GetGuid());

        Assert.NotEqual(Guid.Empty, system.Id);
        Assert.Equal(organizationId, system.OrganizationId);
        Assert.Equal("system", system.ActorType);
        Assert.Equal("maintenance", system.ActorId);
        Assert.Equal("invitation.expired", system.Action);
        Assert.Equal("invitation", system.TargetType);
        Assert.Equal(targetId.ToString(), system.TargetId);
        Assert.Equal(occurredAt, system.OccurredAt);
        Assert.Equal("maintenance", system.CorrelationId);
        Assert.Null(system.BeforeJson);
        Assert.Null(system.AfterJson);
        Assert.Null(system.Reason);
        Assert.Null(userWithoutDetails.OrganizationId);
        Assert.Null(userWithoutDetails.SubjectUserId);
        Assert.Null(userWithoutDetails.Reason);
        Assert.Null(userWithoutDetails.BeforeJson);
        Assert.Null(userWithoutDetails.AfterJson);
    }
}

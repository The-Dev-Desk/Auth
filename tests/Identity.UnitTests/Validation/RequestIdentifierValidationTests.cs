using Identity.Application.Features.Invitations;
using Identity.Application.Features.Invitations.Accept;
using Identity.Application.Features.Invitations.Create;
using Identity.Application.Features.Invitations.Revoke;
using Identity.Application.Features.Memberships;
using Identity.Application.Features.Memberships.ChangeRole;
using Identity.Application.Features.Memberships.Remove;
using Identity.Application.Features.Onboarding;
using Identity.Application.Features.Organizations.Create;
using Identity.Application.Features.Organizations.TransferOwnership;
using Identity.Application.Features.Organizations.Update;
using Identity.Application.Features.Users.Update;
using Identity.Application.Identity;
using Identity.Domain;
using Xunit;

namespace Identity.UnitTests.Validation;

/// <summary>Verifies application-wide validation of request names and identifiers.</summary>
public sealed class RequestIdentifierValidationTests
{
    private const string Issuer = "https://issuer.example.invalid/";
    private const string Subject = "subject";
    private static readonly Guid Id = Guid.Parse("12345678-9abc-4def-8123-456789abcdef");
    private static readonly string Token = InvitationToken.Encode(Id, new byte[32]);

    /// <summary>Checks organization services preserve their validation errors for invalid names.</summary>
    /// <param name="name">The invalid organization name.</param>
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("Bad\nname")]
    public async Task InvalidOrganizationNamesRetainServiceSpecificErrors(string? name)
    {
        var dependencies = new ReachedDependency();
        var onboarding = await Assert.ThrowsAsync<ArgumentException>(() => new OnboardingService(dependencies, dependencies)
            .CreateOrganizationAsync(Issuer, Subject, name!, "key", "correlation"));
        Assert.Equal("organizationName", onboarding.ParamName);
        Assert.Equal(new ArgumentException("The organization name must contain 1 to 200 non-control characters.", onboarding.ParamName).Message, onboarding.Message);

        var create = Assert.Throws<ArgumentException>(() =>
        {
            _ = new CreateOrganizationService(dependencies).CreateAsync(Issuer, Subject, name!, "key", "correlation");
        });
        var update = Assert.Throws<ArgumentException>(() =>
        {
            _ = new UpdateOrganizationService(dependencies).RenameAsync(Issuer, Subject, Id, name!, 0, "correlation");
        });
        var expected = new ArgumentException("The organization name is invalid.", nameof(name)).Message;
        Assert.Equal(expected, create.Message);
        Assert.Equal(expected, update.Message);
    }

    /// <summary>Checks correlation identifier rules at each application entry point.</summary>
    [Fact]
    public async Task CorrelationIdsAreValidatedAtEveryApplicationEntryPoint()
    {
        var dependencies = new ReachedDependency();
        Func<string, Task>[] operations =
        [
            value => new AcceptInvitationService(dependencies, dependencies, TimeProvider.System).AcceptAsync(Issuer, Subject, Token, value, false),
            value => new CreateInvitationService(dependencies, TimeProvider.System).CreateAsync(new(Issuer, Subject, Id, "user@example.invalid", RoleCodes.User, DateTimeOffset.UtcNow.AddDays(1), "key", value)),
            value => new RevokeInvitationService(dependencies, TimeProvider.System).RevokeAsync(Issuer, Subject, Id, Id, 0, value),
            value => new ChangeMembershipRoleService(dependencies).ChangeAsync(new(Issuer, Subject, Id, Id, RoleCodes.User, 0, value)),
            value => new RemoveMembershipService(dependencies).RemoveAsync(new(Issuer, Subject, Id, Id, 0, value)),
            value => new OnboardingService(dependencies, dependencies).CreateOrganizationAsync(Issuer, Subject, "Acme", "key", value),
            value => new CreateOrganizationService(dependencies).CreateAsync(Issuer, Subject, "Acme", "key", value),
            value => new OwnershipTransferService(dependencies).TransferAsync(new(Issuer, Subject, Id, Id, 0, "reason", value)),
            value => new UpdateOrganizationService(dependencies).RenameAsync(Issuer, Subject, Id, "Acme", 0, value),
            value => new UpdateOrganizationService(dependencies).ArchiveAsync(Issuer, Subject, Id, 0, value),
            value => new UpdateTenantUserService(dependencies).UpdateAsync(Issuer, Subject, Id, Id, "Name", 0, value)
        ];

        foreach (var operation in operations)
        {
            foreach (var invalid in new string?[] { null, "", new('a', 65), "bad key", "a/b", "é", "a\n" })
            {
                var exception = await Assert.ThrowsAsync<ArgumentException>(async () => await operation(invalid!));
                Assert.Equal("correlationId", exception.ParamName);
                Assert.Equal(new ArgumentException("The correlation ID is invalid.", "correlationId").Message, exception.Message);
            }

            foreach (var valid in new[] { "a", "aZ09-_.", new string('a', 64) })
            {
                var exception = await Assert.ThrowsAsync<InvalidOperationException>(async () => await operation(valid));
                Assert.Equal("Dependency reached", exception.Message);
            }
        }
    }

    /// <summary>Checks idempotency key rules and service-specific validation messages.</summary>
    [Fact]
    public async Task IdempotencyKeysRetainTheirRulesAndServiceSpecificMessages()
    {
        var dependencies = new ReachedDependency();
        (Func<string, string, Task> Operation, string Message)[] operations =
        [
            ((key, correlation) => new OnboardingService(dependencies, dependencies).CreateOrganizationAsync(Issuer, Subject, "Acme", key, correlation),
                "The idempotency key must contain 1 to 128 ASCII letters, digits, hyphens, underscores or periods."),
            ((key, correlation) => new CreateOrganizationService(dependencies).CreateAsync(Issuer, Subject, "Acme", key, correlation),
                "The idempotency key is invalid."),
            ((key, correlation) => new CreateInvitationService(dependencies, TimeProvider.System).CreateAsync(new(Issuer, Subject, Id, "user@example.invalid", RoleCodes.User, DateTimeOffset.UtcNow.AddDays(1), key, correlation)),
                "The idempotency key is invalid.")
        ];

        foreach (var (operation, message) in operations)
        {
            foreach (var invalid in new string?[] { null, "", new('a', 129), "bad key", "a/b", "é", "a\n" })
            {
                var exception = await Assert.ThrowsAsync<ArgumentException>(async () => await operation(invalid!, "bad correlation"));
                Assert.Equal("idempotencyKey", exception.ParamName);
                Assert.Equal(new ArgumentException(message, "idempotencyKey").Message, exception.Message);
            }

            foreach (var valid in new[] { "a", "aZ09-_.", new string('a', 128) })
            {
                var exception = await Assert.ThrowsAsync<InvalidOperationException>(async () => await operation(valid, "correlation"));
                Assert.Equal("Dependency reached", exception.Message);
            }
        }
    }

    private sealed class ReachedDependency : IIdentityProvider, IInvitationAcceptanceStore, IInvitationCreationStore,
        IInvitationRevocationStore, IMembershipMutationStore, IOnboardingStore,
        IOrganizationCreationStore, IOwnershipTransferStore, IOrganizationUpdateStore, ITenantUserUpdateStore
    {
        private static InvalidOperationException Reached() => new("Dependency reached");

        /// <inheritdoc />
        public Task<IdentityProfile> GetProfileAsync(string issuer, string subject, CancellationToken cancellationToken) => throw Reached();
        /// <inheritdoc />
        public Task<IInvitationAcceptanceTransaction> BeginAsync(IdentityProfile profile, Guid invitationId, string correlationId, CancellationToken cancellationToken) => throw Reached();
        /// <inheritdoc />
        public Task<IInvitationCreationTransaction> BeginAsync(CreateInvitationInput input, string normalizedEmail, CancellationToken cancellationToken) => throw Reached();
        /// <inheritdoc />
        public Task<PreparedInvitation> PrepareAsync(Guid organizationId, CancellationToken cancellationToken) => throw Reached();
        Task<IInvitationRevocationTransaction> IInvitationRevocationStore.BeginAsync(CancellationToken cancellationToken) => throw Reached();
        Task<IMembershipMutationTransaction> IMembershipMutationStore.BeginAsync(CancellationToken cancellationToken) => throw Reached();
        /// <inheritdoc />
        public Task<OnboardingResult> CreateAsync(IdentityProfile profile, string organizationName, string idempotencyKey, string correlationId, CancellationToken cancellationToken) => throw Reached();
        /// <inheritdoc />
        public Task<OrganizationCreationResult> CreateAsync(string issuer, string subject, string name, string idempotencyKey, string correlationId, CancellationToken cancellationToken) => throw Reached();
        /// <inheritdoc />
        public Task<IOwnershipTransferTransaction> BeginAsync(CancellationToken cancellationToken) => throw Reached();
        Task<IOrganizationUpdateTransaction> IOrganizationUpdateStore.BeginAsync(CancellationToken cancellationToken) => throw Reached();
        Task<ITenantUserUpdateTransaction> ITenantUserUpdateStore.BeginAsync(CancellationToken cancellationToken) => throw Reached();
    }
}

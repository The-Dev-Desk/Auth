using System.Security.Cryptography;
using Identity.Application.Features.Invitations;
using Identity.Application.Features.Invitations.Accept;
using Identity.Application.Features.Invitations.Prepare;
using Xunit;

namespace Identity.UnitTests.Features.Invitations;

/// <summary>Verifies invitation preparation requires the invitation secret.</summary>
public sealed class PrepareInvitationTests
{
    /// <summary>Checks that valid credentials permit connection-scoped lookup.</summary>
    /// <returns>A task representing the asynchronous operation.</returns>
    [Fact]
    public async Task ValidSecretReturnsGuidance()
    {
        var id = Guid.NewGuid();
        var secret = RandomNumberGenerator.GetBytes(32);
        var store = new Store(new("member@example.test", SHA256.HashData(secret), OrganizationName: "Example"));
        var lookup = new Lookup();
        var service = new PrepareInvitationService(store, lookup);

        var result = await service.PrepareAsync(InvitationToken.Encode(id, secret), CancellationToken.None);

        Assert.Equal(new PreparedInvitation("member@example.test", InvitationAccountStatus.Existing, OrganizationName: "Example"), result);
        Assert.Equal(id, store.Id);
        Assert.Equal("member@example.test", lookup.Email);
    }

    /// <summary>Checks that malformed, unavailable, and incorrect credentials never trigger an account lookup.</summary>
    /// <returns>A task representing the asynchronous operation.</returns>
    [Fact]
    public async Task InvalidCredentialsDoNotDiscloseAccountStatus()
    {
        var id = Guid.NewGuid();
        var secret = RandomNumberGenerator.GetBytes(32);
        var lookup = new Lookup();
        var store = new Store(new("member@example.test", SHA256.HashData(RandomNumberGenerator.GetBytes(32))));
        var service = new PrepareInvitationService(store, lookup);

        Assert.Null(await service.PrepareAsync("invalid", CancellationToken.None));
        Assert.Null(await service.PrepareAsync(InvitationToken.Encode(id, secret), CancellationToken.None));
        store.Data = null;
        Assert.Null(await service.PrepareAsync(InvitationToken.Encode(id, secret), CancellationToken.None));
        Assert.Null(lookup.Email);
    }

    /// <summary>Checks that replay guidance does not disclose the invited email or look up the account.</summary>
    /// <returns>A task representing the asynchronous operation.</returns>
    [Fact]
    public async Task PreviouslyAcceptedInvitationOmitsEmail()
    {
        var secret = RandomNumberGenerator.GetBytes(32);
        var lookup = new Lookup();
        var service = new PrepareInvitationService(
            new Store(new("member@example.test", SHA256.HashData(secret), true)), lookup);

        var result = await service.PrepareAsync(InvitationToken.Encode(Guid.NewGuid(), secret), CancellationToken.None);

        Assert.Equal(new PreparedInvitation(null, InvitationAccountStatus.Accepted), result);
        Assert.Null(lookup.Email);
    }

    /// <summary>Only a validated invitation reveals its organization's SSO sign-in option.</summary>
    /// <returns>A task representing the asynchronous operation.</returns>
    [Fact]
    public async Task ValidInvitationReturnsOnlyItsOrganizationsSsoConnection()
    {
        var organizationId = Guid.NewGuid();
        var secret = RandomNumberGenerator.GetBytes(32);
        var lookup = new Lookup();
        var connections = new ConnectionLookup();
        var service = new PrepareInvitationService(
            new Store(new("member@example.test", SHA256.HashData(secret), false, organizationId)), lookup,
            new InvitationConnectionPolicy(connections, new Domains(), "database"));

        Assert.Null(await service.PrepareAsync(InvitationToken.Encode(Guid.NewGuid(), new byte[32]), CancellationToken.None));
        Assert.Null(connections.OrganizationId);
        var result = await service.PrepareAsync(InvitationToken.Encode(Guid.NewGuid(), secret), CancellationToken.None);
        Assert.Equal(new PreparedInvitation("member@example.test", InvitationAccountStatus.Unknown, "customer-connection"), result);
        Assert.Equal(organizationId, connections.OrganizationId);
        Assert.Null(lookup.Email);
    }

    /// <summary>A previously accepted invitation can still route to SSO without disclosing email.</summary>
    /// <returns>A task representing the asynchronous operation.</returns>
    [Fact]
    public async Task AcceptedInvitationCanRouteToItsSsoConnection()
    {
        var organizationId = Guid.NewGuid();
        var secret = RandomNumberGenerator.GetBytes(32);
        var service = new PrepareInvitationService(
            new Store(new("member@example.test", SHA256.HashData(secret), true, organizationId)), new Lookup(),
            new InvitationConnectionPolicy(new ConnectionLookup(), new Domains(), "database"));
        var result = await service.PrepareAsync(InvitationToken.Encode(Guid.NewGuid(), secret), CancellationToken.None);
        Assert.Equal(new PreparedInvitation(null, InvitationAccountStatus.Accepted, "customer-connection"), result);
    }

    private sealed class ConnectionLookup : IInvitationConnectionLookup
    {
        public Guid? OrganizationId { get; private set; }
        /// <inheritdoc />
        public Task<InvitationConnection?> FindAsync(Guid organizationId, CancellationToken cancellationToken)
        {
            OrganizationId = organizationId;
            return Task.FromResult<InvitationConnection?>(new("con_customer", "customer-connection"));
        }
    }

    private sealed class Domains : IEnterpriseConnectionDomains
    {
        /// <inheritdoc />
        public Task<bool> IsEmailDomainAllowedAsync(InvitationConnection connection, string email, CancellationToken cancellationToken) =>
            throw new InvalidOperationException("Invitation preparation must not verify an authenticated email.");
    }

    private sealed class Store(InvitationPreparationData? data) : IInvitationPreparationStore
    {
        public InvitationPreparationData? Data { get; set; } = data;
        public Guid Id { get; private set; }

        /// <inheritdoc />
        public Task<InvitationPreparationData?> FindAsync(Guid invitationId, CancellationToken cancellationToken)
        {
            Id = invitationId;
            return Task.FromResult(Data);
        }
    }

    private sealed class Lookup : IInvitationAccountLookup
    {
        public string? Email { get; private set; }

        /// <inheritdoc />
        public Task<InvitationAccountStatus> FindAsync(string email, CancellationToken cancellationToken)
        {
            Email = email;
            return Task.FromResult(InvitationAccountStatus.Existing);
        }
    }
}

using System.Security.Cryptography;
using Identity.Application.Features.Invitations;
using Identity.Application.Features.Invitations.Prepare;
using Xunit;

namespace Identity.UnitTests.Features.Invitations;

/// <summary>Verifies invitation preparation requires the invitation secret.</summary>
public sealed class PrepareInvitationTests
{
    /// <summary>Checks that valid credentials permit connection-scoped lookup.</summary>
    [Fact]
    public async Task ValidSecretReturnsGuidance()
    {
        var id = Guid.NewGuid();
        var secret = RandomNumberGenerator.GetBytes(32);
        var store = new Store(new("member@example.test", SHA256.HashData(secret)));
        var lookup = new Lookup();
        var service = new PrepareInvitationService(store, lookup);

        var result = await service.PrepareAsync(InvitationToken.Encode(id, secret), CancellationToken.None);

        Assert.Equal(new PreparedInvitation("member@example.test", InvitationAccountStatus.Existing), result);
        Assert.Equal(id, store.Id);
        Assert.Equal("member@example.test", lookup.Email);
    }

    /// <summary>Checks that malformed, unavailable, and incorrect credentials never trigger an account lookup.</summary>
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

    private sealed class Store(InvitationPreparationData? data) : IInvitationPreparationStore
    {
        public InvitationPreparationData? Data { get; set; } = data;
        public Guid Id { get; private set; }

        public Task<InvitationPreparationData?> FindAsync(Guid invitationId, CancellationToken cancellationToken)
        {
            Id = invitationId;
            return Task.FromResult(Data);
        }
    }

    private sealed class Lookup : IInvitationAccountLookup
    {
        public string? Email { get; private set; }

        public Task<InvitationAccountStatus> FindAsync(string email, CancellationToken cancellationToken)
        {
            Email = email;
            return Task.FromResult(InvitationAccountStatus.Existing);
        }
    }
}

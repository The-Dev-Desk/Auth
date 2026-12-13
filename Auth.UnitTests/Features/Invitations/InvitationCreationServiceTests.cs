using Auth.Application.Features.Invitations.Create;
using Auth.Domain;
using Xunit;

namespace Auth.UnitTests.Features.Invitations;

/// <summary>Verifies invitation creation input handling and store interactions.</summary>
public sealed class InvitationCreationServiceTests
{
    /// <summary>Checks valid input is normalized and the cancellation token reaches the store.</summary>
    [Fact]
    public async Task ValidRequestPassesCancellationToStore()
    {
        var store = new InvitationCreationStoreFake();
        var service = new CreateInvitationService(store, TimeProvider.System);
        using var cancellation = new CancellationTokenSource();
        var expiresAt = DateTimeOffset.UtcNow.AddDays(1).ToOffset(TimeSpan.FromHours(5));
        var input = new CreateInvitationInput("issuer", "subject", Guid.NewGuid(), "Person@example.invalid", RoleCodes.User,
            expiresAt, "key", "test");

        var result = await service.CreateAsync(input, cancellation.Token);

        Assert.Equal(InvitationCreationStatus.Replayed, result.Status);
        Assert.Equal(1, store.Calls);
        Assert.Equal(cancellation.Token, store.CancellationToken);
        Assert.Equal(input with { ExpiresAt = expiresAt.ToUniversalTime() }, store.Input);
        Assert.Equal(TimeSpan.Zero, store.Input!.ExpiresAt.Offset);
        Assert.Equal("PERSON@EXAMPLE.INVALID", store.NormalizedEmail);
    }

    /// <summary>Checks invalid input throws synchronously without accessing the store.</summary>
    [Fact]
    public void InvalidInputThrowsSynchronouslyBeforeCallingStore()
    {
        var store = new InvitationCreationStoreFake();
        var service = new CreateInvitationService(store, TimeProvider.System);

        Assert.Throws<ArgumentException>(() =>
        {
            _ = service.CreateAsync(new("issuer", "subject", Guid.NewGuid(), "invalid", RoleCodes.User,
                DateTimeOffset.UtcNow.AddDays(1), "key", "test"));
        });
        Assert.Equal(0, store.Calls);
    }

    /// <summary>Checks synchronous and asynchronous store failures retain their behavior.</summary>
    [Fact]
    public async Task StoreFailuresPreserveSynchronousAndAsynchronousBehavior()
    {
        var store = new InvitationCreationStoreFake { SynchronousError = new ArgumentException("synchronous store failure") };
        var service = new CreateInvitationService(store, TimeProvider.System);
        Task<InvitationCreationResult> Create() => service.CreateAsync(new("issuer", "subject", Guid.NewGuid(), "person@example.invalid", RoleCodes.User,
            DateTimeOffset.UtcNow.AddDays(1), "key", "test"));

        var synchronous = Assert.Throws<ArgumentException>(() => { _ = Create(); });
        Assert.Equal("synchronous store failure", synchronous.Message);
        store.SynchronousError = null;
        store.AsynchronousError = new ArgumentException("asynchronous store failure");
        var operation = Create();
        var asynchronous = await Assert.ThrowsAsync<ArgumentException>(() => operation);
        Assert.Equal("asynchronous store failure", asynchronous.Message);
        Assert.Equal(2, store.Calls);
    }
}

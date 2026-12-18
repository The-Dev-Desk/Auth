using Identity.Application.Features.Invitations.Create;
using Identity.Domain;
using Xunit;

namespace Identity.UnitTests.Features.Invitations;

/// <summary>Verifies invitation creation input handling and store interactions.</summary>
public sealed class InvitationCreationServiceTests
{
    /// <summary>Checks valid input is normalized and the cancellation token reaches the store.</summary>
    /// <returns>A task representing the asynchronous operation.</returns>
    [Fact]
    public async Task ValidRequestPassesCancellationToStore()
    {
        var store = new InvitationCreationStoreFake();
        var service = new CreateInvitationService(store, TimeProvider.System);
        using var cancellation = new CancellationTokenSource();
        var expiresAt = DateTimeOffset.UtcNow.AddDays(1).ToOffset(TimeSpan.FromHours(5));
        var input = new CreateInvitationInput("issuer", "subject", Guid.NewGuid(), "Person@example.invalid", RoleCodes.Member,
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
            _ = service.CreateAsync(new("issuer", "subject", Guid.NewGuid(), "invalid", RoleCodes.Member,
                DateTimeOffset.UtcNow.AddDays(1), "key", "test"));
        });
        Assert.Equal(0, store.Calls);
    }

    /// <summary>Checks invalid invitation fields preserve their exception parameter names and do not reach the store.</summary>
    /// <param name="field">The invalid input field.</param>
    [Theory]
    [InlineData("organizationId")]
    [InlineData("email")]
    [InlineData("role")]
    [InlineData("expiresAt")]
    [InlineData("idempotencyKey")]
    public void InvalidFieldsPreserveParameterNames(string field)
    {
        var store = new InvitationCreationStoreFake();
        var service = new CreateInvitationService(store, TimeProvider.System);
        var input = new CreateInvitationInput("issuer", "subject", Guid.NewGuid(), "person@example.invalid", RoleCodes.Member,
            DateTimeOffset.UtcNow.AddDays(1), "key", "test");
        input = field switch
        {
            "organizationId" => input with { OrganizationId = Guid.Empty },
            "email" => input with { Email = "invalid" },
            "role" => input with { Role = RoleCodes.Owner },
            "expiresAt" => input with { ExpiresAt = DateTimeOffset.UtcNow.AddDays(-1) },
            "idempotencyKey" => input with { IdempotencyKey = "bad key" },
            _ => throw new InvalidOperationException("Unknown test field.")
        };

        var error = field == "expiresAt"
            ? Assert.Throws<ArgumentOutOfRangeException>(() => { _ = service.CreateAsync(input); })
            : Assert.Throws<ArgumentException>(() => { _ = service.CreateAsync(input); });
        Assert.Equal(field, error.ParamName);
        Assert.Equal(0, store.Calls);
    }

    /// <summary>Checks the order of invitation field validation before store access.</summary>
    [Fact]
    public void InvitationValidationPreservesFieldPrecedence()
    {
        var store = new InvitationCreationStoreFake();
        var service = new CreateInvitationService(store, TimeProvider.System);
        var input = new CreateInvitationInput("issuer", "subject", Guid.Empty, "invalid", RoleCodes.Owner,
            DateTimeOffset.UtcNow.AddDays(-1), "bad key", "bad correlation");

        Assert.Equal("organizationId", Assert.Throws<ArgumentException>(() => { _ = service.CreateAsync(input); }).ParamName);
        input = input with { OrganizationId = Guid.NewGuid() };
        Assert.Equal("email", Assert.Throws<ArgumentException>(() => { _ = service.CreateAsync(input); }).ParamName);
        input = input with { Email = "person@example.invalid" };
        Assert.Equal("role", Assert.Throws<ArgumentException>(() => { _ = service.CreateAsync(input); }).ParamName);
        input = input with { Role = RoleCodes.Member };
        Assert.Equal("expiresAt", Assert.Throws<ArgumentOutOfRangeException>(() => { _ = service.CreateAsync(input); }).ParamName);
        input = input with { ExpiresAt = DateTimeOffset.UtcNow.AddDays(1) };
        Assert.Equal("idempotencyKey", Assert.Throws<ArgumentException>(() => { _ = service.CreateAsync(input); }).ParamName);
        input = input with { IdempotencyKey = "key" };
        Assert.Equal("correlationId", Assert.Throws<ArgumentException>(() => { _ = service.CreateAsync(input); }).ParamName);
        Assert.Equal(0, store.Calls);
    }

    /// <summary>Checks synchronous and asynchronous store failures retain their behavior.</summary>
    /// <returns>A task representing the asynchronous operation.</returns>
    [Fact]
    public async Task StoreFailuresPreserveSynchronousAndAsynchronousBehavior()
    {
        var store = new InvitationCreationStoreFake { SynchronousError = new ArgumentException("synchronous store failure") };
        var service = new CreateInvitationService(store, TimeProvider.System);
        Task<InvitationCreationResult> Create() => service.CreateAsync(new("issuer", "subject", Guid.NewGuid(), "person@example.invalid", RoleCodes.Member,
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

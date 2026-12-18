using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using Identity.Api.Hosting;
using Identity.Application.Features.Invitations.Accept;
using Identity.Application.Features.Organizations.Sso;
using Identity.Application.Identity;
using Identity.Contracts.V1.Memberships;
using Identity.Contracts.V1.Organizations;
using Identity.Domain;
using Identity.Infrastructure.Persistence.Entities;
using Identity.Infrastructure.Persistence.Organizations.Sso;
using Identity.Infrastructure.Security;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Xunit;
using CreateOrganizationResponse = Identity.Contracts.V1.Onboarding.CreateOrganizationResponse;

namespace Identity.IntegrationTests.Features.Organizations;

/// <summary>Verifies tenant-scoped setup ticket issuance with real database transactions.</summary>
/// <param name="fixture">The test fixture.</param>
[Collection(DatabaseCollection.Name)]
public sealed class SsoSetupHttpTests(DatabaseFixture fixture) : HttpTestBase(fixture)
{
    /// <summary>Only administrators can reserve and resume their own connection.</summary>
    /// <returns>A task representing the asynchronous operation.</returns>
    [Fact]
    public async Task SetupRechecksAccessAndPersistsOneBinding()
    {
        using var key = RSA.Create(2048);
        var provider = new SetupProvider();
        var keys = new FakeInvitationKeys();
        using var factory = CreateFactory(key, new FakeIdentityProvider { Connection = "test-connection" },
            invitationKeys: keys, enterpriseSsoEnabled: true, ssoSetupProvider: provider);
        using var client = CreateClient(factory);
        var ownerToken = Token(key, Guid.NewGuid().ToString("N"));
        var otherToken = Token(key, Guid.NewGuid().ToString("N"));
        using var ownerResponse = await Send(client, ownerToken, "owner-setup", "Owner org");
        using var otherResponse = await Send(client, otherToken, "other-setup", "Other org");
        var owner = (await ownerResponse.Content.ReadFromJsonAsync<CreateOrganizationResponse>())!;
        var other = (await otherResponse.Content.ReadFromJsonAsync<CreateOrganizationResponse>())!;
        var path = $"/v1/organizations/{owner.OrganizationId:D}/sso/setup";
        using var inaccessible = await Mutate(client, HttpMethod.Post, path, otherToken, owner.OrganizationId, null, null);
        Assert.Equal(HttpStatusCode.NotFound, inaccessible.StatusCode);
        Assert.Equal(0, provider.Calls);

        await using var db = CreateContext();
        db.Add(new Membership { Id = Guid.NewGuid(), OrganizationId = owner.OrganizationId, UserId = other.UserId, RoleCode = RoleCodes.Member, IsActive = true });
        await db.SaveChangesAsync();
        using var forbidden = await Mutate(client, HttpMethod.Post, path, otherToken, owner.OrganizationId, null, null);
        Assert.Equal(HttpStatusCode.Forbidden, forbidden.StatusCode);
        Assert.Equal(0, provider.Calls);

        using var first = await Mutate(client, HttpMethod.Post, path, ownerToken, owner.OrganizationId, null, null);
        Assert.Equal(HttpStatusCode.OK, first.StatusCode);
        Assert.True(first.Headers.CacheControl?.NoStore);
        Assert.Equal("https://identity.example.invalid/setup?ticket=secret",
            (await first.Content.ReadFromJsonAsync<SsoSetupResponse>())?.Ticket);
        var binding = await db.Set<OrganizationSsoConnection>().AsNoTracking().SingleAsync(x => x.OrganizationId == owner.OrganizationId);
        Assert.Equal(binding.ConnectionName, provider.Name);
        Assert.Equal("pending", binding.Status);
        Assert.Null(binding.ConnectionId);
        Assert.Null(binding.IssuanceOperationId);
        var storedTicket = await db.Set<OrganizationSsoTicket>().AsNoTracking()
            .SingleAsync(x => x.OrganizationId == owner.OrganizationId);
        Assert.Equal(owner.UserId, storedTicket.ActorUserId);
        Assert.DoesNotContain("secret", Encoding.UTF8.GetString(storedTicket.Ciphertext), StringComparison.Ordinal);
        var protector = new SsoTicketProtector(keys);
        Assert.Equal(new Uri("https://identity.example.invalid/setup?ticket=secret"),
            await protector.UnprotectAsync(owner.OrganizationId, owner.UserId, storedTicket.Id,
                new(storedTicket.KeyVersion, storedTicket.Nonce, storedTicket.Ciphertext, storedTicket.Tag), CancellationToken.None));
        using var pendingLogin = await client.GetAsync($"/v1/sso/{owner.OrganizationId:D}");
        Assert.Equal(HttpStatusCode.NotFound, pendingLogin.StatusCode);

        provider.FoundId = "con_existing";
        using var retry = await Mutate(client, HttpMethod.Post, path, ownerToken, owner.OrganizationId, null, null);
        Assert.Equal(HttpStatusCode.OK, retry.StatusCode);
        Assert.True(provider.ExistingTicket);
        Assert.Equal("con_existing", (await db.Set<OrganizationSsoConnection>().AsNoTracking()
            .SingleAsync(x => x.OrganizationId == owner.OrganizationId)).ConnectionId);
        Assert.Equal(1, await db.Set<OrganizationSsoConnection>().CountAsync(x => x.OrganizationId == owner.OrganizationId));
        var audits = await db.AuditRecords.Where(x => x.OrganizationId == owner.OrganizationId &&
            x.Action.StartsWith("organization.sso_setup")).ToListAsync();
        Assert.Equal(3, audits.Count);
        Assert.All(audits, audit => Assert.DoesNotContain("secret", audit.AfterJson ?? "", StringComparison.Ordinal));

        var activationPath = $"/v1/organizations/{owner.OrganizationId:D}/sso/activate";
        using var notReady = await Mutate(client, HttpMethod.Post, activationPath, ownerToken, owner.OrganizationId, null, null);
        Assert.Equal(HttpStatusCode.Conflict, notReady.StatusCode);
        Assert.Equal("pending", (await db.Set<OrganizationSsoConnection>().AsNoTracking()
            .SingleAsync(x => x.OrganizationId == owner.OrganizationId)).Status);
        provider.Ready = true;
        using var activated = await Mutate(client, HttpMethod.Post, activationPath, ownerToken, owner.OrganizationId, null, null);
        Assert.Equal(HttpStatusCode.OK, activated.StatusCode);
        Assert.Equal("active", (await activated.Content.ReadFromJsonAsync<SsoStatusResponse>())?.Status);
        using var activeLogin = await client.GetAsync($"/v1/sso/{owner.OrganizationId:D}");
        Assert.Equal(HttpStatusCode.OK, activeLogin.StatusCode);
        Assert.True(activeLogin.Headers.CacheControl?.NoStore);
        Assert.Equal(binding.ConnectionName, (await activeLogin.Content.ReadFromJsonAsync<SsoLoginResponse>())?.Connection);
        provider.FailRevocation = true;
        using var pendingRevocation = await Mutate(client, HttpMethod.Post, $"/v1/organizations/{owner.OrganizationId:D}/sso/disable",
            ownerToken, owner.OrganizationId, null, null);
        Assert.Equal(HttpStatusCode.ServiceUnavailable, pendingRevocation.StatusCode);
        Assert.Equal("disabled", (await db.Set<OrganizationSsoConnection>().AsNoTracking()
            .SingleAsync(x => x.OrganizationId == owner.OrganizationId)).Status);
        Assert.Equal(2, await db.Set<OrganizationSsoTicket>().CountAsync(x =>
            x.OrganizationId == owner.OrganizationId && x.RevocationRequestedAt == null));
        provider.FailRevocation = false;
        using var disabled = await Mutate(client, HttpMethod.Post, $"/v1/organizations/{owner.OrganizationId:D}/sso/disable",
            ownerToken, owner.OrganizationId, null, null);
        Assert.Equal(HttpStatusCode.OK, disabled.StatusCode);
        Assert.Equal("disabled", (await disabled.Content.ReadFromJsonAsync<SsoStatusResponse>())?.Status);
        Assert.Equal(2, provider.Revocations);
        Assert.Equal(0, await db.Set<OrganizationSsoTicket>().CountAsync(x =>
            x.OrganizationId == owner.OrganizationId && x.RevocationRequestedAt == null));
        Assert.Equal("disabled", (await db.Set<OrganizationSsoConnection>().AsNoTracking()
            .SingleAsync(x => x.OrganizationId == owner.OrganizationId)).Status);
        using var disabledLogin = await client.GetAsync($"/v1/sso/{owner.OrganizationId:D}");
        Assert.Equal(HttpStatusCode.NotFound, disabledLogin.StatusCode);
        using var reactivation = await Mutate(client, HttpMethod.Post, activationPath, ownerToken, owner.OrganizationId, null, null);
        Assert.Equal(HttpStatusCode.Conflict, reactivation.StatusCode);
    }

    /// <summary>A confirmed rate limit clears the matching fence and permits a retry.</summary>
    /// <param name="active">Whether the connection is active before the issuance attempt.</param>
    /// <returns>A task representing the asynchronous operation.</returns>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task RateLimitedIssuanceCanBeRetried(bool active)
    {
        using var key = RSA.Create(2048);
        var provider = new SetupProvider();
        using var factory = CreateFactory(key, new FakeIdentityProvider { Connection = "test-connection" },
            invitationKeys: new FakeInvitationKeys(), enterpriseSsoEnabled: true, ssoSetupProvider: provider);
        using var client = CreateClient(factory);
        var token = Token(key, Guid.NewGuid().ToString("N"));
        using var response = await Send(client, token, $"sso-rate-limit-{active}", "Rate limited org");
        var owner = (await response.Content.ReadFromJsonAsync<CreateOrganizationResponse>())!;
        var path = $"/v1/organizations/{owner.OrganizationId:D}/sso";
        if (active)
        {
            using var initial = await Mutate(client, HttpMethod.Post, $"{path}/setup", token, owner.OrganizationId, null, null);
            Assert.Equal(HttpStatusCode.OK, initial.StatusCode);
            provider.FoundId = $"con_{owner.OrganizationId:N}";
            provider.Ready = true;
            using var activation = await Mutate(client, HttpMethod.Post, $"{path}/activate", token, owner.OrganizationId, null, null);
            Assert.Equal(HttpStatusCode.OK, activation.StatusCode);
        }
        provider.BeforeTicket = () => Task.FromException(new SsoProviderException(SsoProviderFailure.RateLimited));
        using var limited = await Mutate(client, HttpMethod.Post, $"{path}/setup", token, owner.OrganizationId, null, null);
        Assert.Equal(HttpStatusCode.TooManyRequests, limited.StatusCode);
        await using var db = CreateContext();
        Assert.Null((await db.Set<OrganizationSsoConnection>().AsNoTracking()
            .SingleAsync(x => x.OrganizationId == owner.OrganizationId)).IssuanceOperationId);
        if (active)
        {
            using var login = await client.GetAsync($"/v1/sso/{owner.OrganizationId:D}");
            Assert.Equal(HttpStatusCode.OK, login.StatusCode);
        }
        provider.BeforeTicket = null;
        using var retry = await Mutate(client, HttpMethod.Post, $"{path}/setup", token, owner.OrganizationId, null, null);
        Assert.Equal(HttpStatusCode.OK, retry.StatusCode);
    }

    /// <summary>A lost provider response leaves a durable fence that blocks retries and activation.</summary>
    /// <returns>A task representing the asynchronous operation.</returns>
    [Fact]
    public async Task LostTicketResponseBlocksFurtherSetupAndActivation()
    {
        using var key = RSA.Create(2048);
        var provider = new SetupProvider
        {
            BeforeTicket = () => Task.FromException(new IdentityProviderUnavailableException("response lost"))
        };
        using var factory = CreateFactory(key, new FakeIdentityProvider { Connection = "test-connection" },
            invitationKeys: new FakeInvitationKeys(), enterpriseSsoEnabled: true, ssoSetupProvider: provider);
        using var client = CreateClient(factory);
        var token = Token(key, Guid.NewGuid().ToString("N"));
        using var response = await Send(client, token, "sso-lost-ticket", "Lost ticket org");
        var owner = (await response.Content.ReadFromJsonAsync<CreateOrganizationResponse>())!;
        var path = $"/v1/organizations/{owner.OrganizationId:D}/sso";
        using var failed = await Mutate(client, HttpMethod.Post, $"{path}/setup", token, owner.OrganizationId, null, null);
        Assert.Equal(HttpStatusCode.ServiceUnavailable, failed.StatusCode);

        await using var db = CreateContext();
        var binding = await db.Set<OrganizationSsoConnection>().AsNoTracking()
            .SingleAsync(x => x.OrganizationId == owner.OrganizationId);
        Assert.NotNull(binding.IssuanceOperationId);
        Assert.Equal(binding.IssuanceOperationId, provider.OperationId);
        Assert.False(await db.Set<OrganizationSsoTicket>().AnyAsync(x => x.OrganizationId == owner.OrganizationId));
        var calls = provider.Calls;
        using var retry = await Mutate(client, HttpMethod.Post, $"{path}/setup", token, owner.OrganizationId, null, null);
        using var activation = await Mutate(client, HttpMethod.Post, $"{path}/activate", token, owner.OrganizationId, null, null);
        using var status = await GetTenant(client, path, "Bearer", token, owner.OrganizationId);
        Assert.Equal(HttpStatusCode.Conflict, retry.StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, activation.StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, status.StatusCode);
        Assert.Equal(calls, provider.Calls);

        var otherId = Guid.NewGuid();
        var protectedTicket = await new SsoTicketProtector(new FakeInvitationKeys()).ProtectAsync(
            owner.OrganizationId, owner.UserId, otherId, new Uri("https://identity.example.invalid/setup?ticket=other"),
            CancellationToken.None);
        await using var scope = factory.Services.CreateAsyncScope();
        var store = scope.ServiceProvider.GetRequiredService<ISsoSetupStore>();
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            store.ClearRejectedIssuanceAsync(owner.OrganizationId, otherId, CancellationToken.None));
        await Assert.ThrowsAsync<InvalidOperationException>(() => store.TrackIssuedTicketAsync(
            new(otherId, owner.OrganizationId, owner.UserId, "ssp_test", protectedTicket), CancellationToken.None));
        Assert.False(await db.Set<OrganizationSsoTicket>().AsNoTracking().AnyAsync(x => x.Id == otherId));
        Assert.Equal(binding.IssuanceOperationId, (await db.Set<OrganizationSsoConnection>().AsNoTracking()
            .SingleAsync(x => x.OrganizationId == owner.OrganizationId)).IssuanceOperationId);

        await using var restrictedDb = CreateContext();
        await restrictedDb.Database.OpenConnectionAsync();
        await restrictedDb.Database.ExecuteSqlRawAsync("EXECUTE AS USER = 'identity_api_test'");
        try
        {
            var restrictedStore = new SsoSetupStore(restrictedDb, TimeProvider.System);
            await restrictedStore.QueueUnreturnedTicketAsync(new(otherId, owner.OrganizationId, owner.UserId, "ssp_test", protectedTicket),
                CancellationToken.None);
            Assert.Equal(binding.IssuanceOperationId, (await db.Set<OrganizationSsoConnection>().AsNoTracking()
                .SingleAsync(x => x.OrganizationId == owner.OrganizationId)).IssuanceOperationId);

            var issuanceId = binding.IssuanceOperationId.Value;
            var returnedTicket = await new SsoTicketProtector(new FakeInvitationKeys()).ProtectAsync(
                owner.OrganizationId, owner.UserId, issuanceId, new Uri("https://identity.example.invalid/setup?ticket=returned"),
                CancellationToken.None);
            await restrictedStore.QueueUnreturnedTicketAsync(new(issuanceId, owner.OrganizationId, owner.UserId, "ssp_test", returnedTicket),
                CancellationToken.None);
            Assert.Null((await db.Set<OrganizationSsoConnection>().AsNoTracking()
                .SingleAsync(x => x.OrganizationId == owner.OrganizationId)).IssuanceOperationId);
            Assert.NotNull((await db.Set<OrganizationSsoTicket>().AsNoTracking().SingleAsync(x => x.Id == issuanceId)).RevocationRequiredAt);
        }
        finally
        {
            await restrictedDb.Database.ExecuteSqlRawAsync("REVERT");
        }
    }

    /// <summary>Concurrent setup cannot issue a second ticket while the first provider call is in progress.</summary>
    /// <returns>A task representing the asynchronous operation.</returns>
    [Fact]
    public async Task ConcurrentTicketIssuanceIsFenced()
    {
        using var key = RSA.Create(2048);
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var provider = new SetupProvider { BeforeTicket = () => { entered.SetResult(); return release.Task; } };
        using var factory = CreateFactory(key, new FakeIdentityProvider { Connection = "test-connection" },
            invitationKeys: new FakeInvitationKeys(), enterpriseSsoEnabled: true, ssoSetupProvider: provider);
        using var client = CreateClient(factory);
        var token = Token(key, Guid.NewGuid().ToString("N"));
        using var response = await Send(client, token, "sso-fenced", "Fenced org");
        var owner = (await response.Content.ReadFromJsonAsync<CreateOrganizationResponse>())!;
        var path = $"/v1/organizations/{owner.OrganizationId:D}/sso/setup";
        var first = Mutate(client, HttpMethod.Post, path, token, owner.OrganizationId, null, null);
        try
        {
            await entered.Task.WaitAsync(TimeSpan.FromSeconds(10));
            using var second = await Mutate(client, HttpMethod.Post, path, token, owner.OrganizationId, null, null);
            Assert.Equal(HttpStatusCode.Conflict, second.StatusCode);
        }
        finally
        {
            release.TrySetResult();
        }
        using var completed = await first;
        Assert.Equal(HttpStatusCode.OK, completed.StatusCode);
        await using var db = CreateContext();
        Assert.Null((await db.Set<OrganizationSsoConnection>().AsNoTracking()
            .SingleAsync(x => x.OrganizationId == owner.OrganizationId)).IssuanceOperationId);
    }

    /// <summary>Recovery revokes a tracked ticket after its issuer loses organization access.</summary>
    /// <returns>A task representing the asynchronous operation.</returns>
    [Fact]
    public async Task RecoveryRevokesTicketWhenAdministratorLosesMembership()
    {
        using var key = RSA.Create(2048);
        var provider = new SetupProvider();
        using var factory = CreateFactory(key, new FakeIdentityProvider { Connection = "test-connection" },
            invitationKeys: new FakeInvitationKeys(), enterpriseSsoEnabled: true, ssoSetupProvider: provider);
        using var client = CreateClient(factory);
        var token = Token(key, Guid.NewGuid().ToString("N"));
        using var response = await Send(client, token, "sso-recovery-owner", "Recovery org");
        var owner = (await response.Content.ReadFromJsonAsync<CreateOrganizationResponse>())!;
        using var setup = await Mutate(client, HttpMethod.Post, $"/v1/organizations/{owner.OrganizationId:D}/sso/setup",
            token, owner.OrganizationId, null, null);
        Assert.Equal(HttpStatusCode.OK, setup.StatusCode);
        await using var db = CreateContext();
        var membership = await db.Memberships.SingleAsync(x => x.OrganizationId == owner.OrganizationId && x.UserId == owner.UserId);
        await using var scope = factory.Services.CreateAsyncScope();
        var store = scope.ServiceProvider.GetRequiredService<ISsoSetupStore>();
        Assert.DoesNotContain(await store.FindRevocationCandidatesAsync(100, CancellationToken.None),
            x => x.OrganizationId == owner.OrganizationId);
        membership.IsActive = false;
        await db.SaveChangesAsync();
        Assert.Contains(await store.FindRevocationCandidatesAsync(100, CancellationToken.None),
            x => x.OrganizationId == owner.OrganizationId);
        var worker = new SsoTicketRecoveryWorker(factory.Services.GetRequiredService<IServiceScopeFactory>(),
            factory.Services.GetRequiredService<ILogger<SsoTicketRecoveryWorker>>());
        provider.FailRevocation = true;
        await worker.ProcessAsync(CancellationToken.None);
        var pendingTicket = await db.Set<OrganizationSsoTicket>().SingleAsync(x => x.OrganizationId == owner.OrganizationId);
        Assert.Null(pendingTicket.RevocationRequestedAt);
        Assert.NotNull(pendingTicket.LastRevocationAttemptAt);
        Assert.DoesNotContain(await store.FindRevocationCandidatesAsync(100, CancellationToken.None),
            x => x.OrganizationId == owner.OrganizationId);
        pendingTicket.LastRevocationAttemptAt = DateTimeOffset.UtcNow.AddMinutes(-2);
        await db.SaveChangesAsync();
        provider.FailRevocation = false;
        await worker.ProcessAsync(CancellationToken.None);
        Assert.Equal(1, provider.Revocations);
        var acknowledged = await db.Set<OrganizationSsoTicket>().AsNoTracking()
            .SingleAsync(x => x.OrganizationId == owner.OrganizationId);
        Assert.NotNull(acknowledged.RevocationRequestedAt);
        Assert.NotNull(acknowledged.RevocationRequiredAt);
        membership.IsActive = true;
        await db.SaveChangesAsync();
        Assert.DoesNotContain(await store.FindRevocationCandidatesAsync(100, CancellationToken.None),
            x => x.OrganizationId == owner.OrganizationId);
        var oldAttempt = DateTimeOffset.UtcNow.AddHours(-7);
        pendingTicket.RevocationRequestedAt = oldAttempt;
        pendingTicket.LastRevocationAttemptAt = oldAttempt;
        pendingTicket.RevocationRequiredAt = null;
        await db.SaveChangesAsync();
        Assert.Contains(await store.FindRevocationCandidatesAsync(100, CancellationToken.None),
            x => x.OrganizationId == owner.OrganizationId);
        provider.FailRevocation = true;
        await worker.ProcessAsync(CancellationToken.None);
        Assert.Equal(1, provider.Revocations);
        Assert.DoesNotContain(await store.FindRevocationCandidatesAsync(100, CancellationToken.None),
            x => x.OrganizationId == owner.OrganizationId);
        pendingTicket.LastRevocationAttemptAt = DateTimeOffset.UtcNow.AddMinutes(-2);
        await db.SaveChangesAsync();
        Assert.Contains(await store.FindRevocationCandidatesAsync(100, CancellationToken.None),
            x => x.OrganizationId == owner.OrganizationId);
        provider.FailRevocation = false;
        await worker.ProcessAsync(CancellationToken.None);
        Assert.Equal(2, provider.Revocations);
        Assert.DoesNotContain(await store.FindRevocationCandidatesAsync(100, CancellationToken.None),
            x => x.OrganizationId == owner.OrganizationId);

        await db.Entry(pendingTicket).ReloadAsync();
        pendingTicket.RevocationRequestedAt = oldAttempt;
        pendingTicket.LastRevocationAttemptAt = oldAttempt;
        await db.SaveChangesAsync();
        await using var restrictedDb = CreateContext();
        await restrictedDb.Database.OpenConnectionAsync();
        await restrictedDb.Database.ExecuteSqlRawAsync("EXECUTE AS USER = 'identity_api_test'");
        try
        {
            var restrictedStore = new SsoSetupStore(restrictedDb, TimeProvider.System);
            Assert.Contains(await restrictedStore.FindRevocationCandidatesAsync(100, CancellationToken.None),
                x => x.Id == pendingTicket.Id);
            Assert.True(await restrictedStore.ClaimRevocationAttemptAsync(pendingTicket.Id, CancellationToken.None));
            Assert.False(await restrictedStore.ClaimRevocationAttemptAsync(pendingTicket.Id, CancellationToken.None));
            await restrictedStore.MarkRevocationRequestedAsync(pendingTicket.Id, CancellationToken.None);
        }
        finally
        {
            await restrictedDb.Database.ExecuteSqlRawAsync("REVERT");
        }
    }

    /// <summary>A withheld ticket remains queued when immediate revocation fails and access is restored.</summary>
    /// <returns>A task representing the asynchronous operation.</returns>
    [Fact]
    public async Task RecoveryRetriesUnreturnedTicketAfterAuthorizationRace()
    {
        using var key = RSA.Create(2048);
        var provider = new SetupProvider { FailRevocation = true };
        using var factory = CreateFactory(key, new FakeIdentityProvider { Connection = "test-connection" },
            invitationKeys: new FakeInvitationKeys(), enterpriseSsoEnabled: true, ssoSetupProvider: provider);
        using var client = CreateClient(factory);
        var token = Token(key, Guid.NewGuid().ToString("N"));
        using var response = await Send(client, token, "sso-withheld-owner", "Withheld ticket org");
        var owner = (await response.Content.ReadFromJsonAsync<CreateOrganizationResponse>())!;
        provider.BeforeTicket = async () =>
        {
            await using var mutation = CreateContext();
            var membership = await mutation.Memberships.SingleAsync(x =>
                x.OrganizationId == owner.OrganizationId && x.UserId == owner.UserId);
            membership.IsActive = false;
            await mutation.SaveChangesAsync();
        };

        using var setup = await Mutate(client, HttpMethod.Post, $"/v1/organizations/{owner.OrganizationId:D}/sso/setup",
            token, owner.OrganizationId, null, null);
        Assert.Equal(HttpStatusCode.ServiceUnavailable, setup.StatusCode);

        await using var db = CreateContext();
        var stored = await db.Set<OrganizationSsoTicket>().SingleAsync(x => x.OrganizationId == owner.OrganizationId);
        Assert.NotNull(stored.RevocationRequiredAt);
        Assert.Null(stored.RevocationRequestedAt);
        Assert.DoesNotContain("secret", Encoding.UTF8.GetString(stored.Ciphertext), StringComparison.Ordinal);
        var membership = await db.Memberships.SingleAsync(x => x.OrganizationId == owner.OrganizationId && x.UserId == owner.UserId);
        membership.IsActive = true;
        stored.LastRevocationAttemptAt = DateTimeOffset.UtcNow.AddMinutes(-2);
        await db.SaveChangesAsync();

        provider.FailRevocation = false;
        var worker = new SsoTicketRecoveryWorker(factory.Services.GetRequiredService<IServiceScopeFactory>(),
            factory.Services.GetRequiredService<ILogger<SsoTicketRecoveryWorker>>());
        await worker.ProcessAsync(CancellationToken.None);
        Assert.Equal(1, provider.Revocations);
        Assert.NotNull((await db.Set<OrganizationSsoTicket>().AsNoTracking()
            .SingleAsync(x => x.Id == stored.Id)).RevocationRequestedAt);
    }

    /// <summary>Abandoned delivery leases are recovered, but stale recovery scans cannot claim delivered tickets.</summary>
    /// <returns>A task representing the asynchronous operation.</returns>
    [Fact]
    public async Task RecoveryRespectsDeliveryLeasesAndRechecksCandidates()
    {
        using var key = RSA.Create(2048);
        var keys = new FakeInvitationKeys();
        var provider = new SetupProvider();
        using var factory = CreateFactory(key, new FakeIdentityProvider { Connection = "test-connection" },
            invitationKeys: keys, enterpriseSsoEnabled: true, ssoSetupProvider: provider);
        using var client = CreateClient(factory);
        var token = Token(key, Guid.NewGuid().ToString("N"));
        using var response = await Send(client, token, "sso-lease-owner", "Lease org");
        var owner = (await response.Content.ReadFromJsonAsync<CreateOrganizationResponse>())!;
        using var setup = await Mutate(client, HttpMethod.Post, $"/v1/organizations/{owner.OrganizationId:D}/sso/setup",
            token, owner.OrganizationId, null, null);
        Assert.Equal(HttpStatusCode.OK, setup.StatusCode);

        var protector = new SsoTicketProtector(keys);
        var uri = new Uri("https://identity.example.invalid/setup?ticket=secret");
        var abandonedId = Guid.NewGuid();
        var releasedId = Guid.NewGuid();
        await using var scope = factory.Services.CreateAsyncScope();
        var store = scope.ServiceProvider.GetRequiredService<ISsoSetupStore>();
        await using var markerDb = CreateContext();
        foreach (var id in new[] { abandonedId, releasedId })
        {
            var protectedTicket = await protector.ProtectAsync(owner.OrganizationId, owner.UserId, id, uri, CancellationToken.None);
            await markerDb.Set<OrganizationSsoConnection>().Where(x => x.OrganizationId == owner.OrganizationId)
                .ExecuteUpdateAsync(setters => setters.SetProperty(x => x.IssuanceOperationId, id));
            await store.TrackIssuedTicketAsync(new(id, owner.OrganizationId, owner.UserId, "ssp_test", protectedTicket),
                CancellationToken.None);
        }
        Assert.False(await store.ClaimRevocationAttemptAsync(abandonedId, CancellationToken.None));
        await using var db = CreateContext();
        var oldAttempt = DateTimeOffset.UtcNow.AddMinutes(-2);
        await db.Set<OrganizationSsoTicket>().Where(x => x.Id == abandonedId || x.Id == releasedId)
            .ExecuteUpdateAsync(setters => setters.SetProperty(x => x.LastRevocationAttemptAt, oldAttempt));
        Assert.Contains(await store.FindRevocationCandidatesAsync(100, CancellationToken.None), x => x.Id == releasedId);
        await db.Set<OrganizationSsoTicket>().Where(x => x.Id == releasedId)
            .ExecuteUpdateAsync(setters => setters.SetProperty(x => x.RevocationRequiredAt, (DateTimeOffset?)null)
                .SetProperty(x => x.LastRevocationAttemptAt, (DateTimeOffset?)null));
        Assert.False(await store.ClaimRevocationAttemptAsync(releasedId, CancellationToken.None));

        var worker = new SsoTicketRecoveryWorker(factory.Services.GetRequiredService<IServiceScopeFactory>(),
            factory.Services.GetRequiredService<ILogger<SsoTicketRecoveryWorker>>());
        await worker.ProcessAsync(CancellationToken.None);
        Assert.Equal(1, provider.Revocations);
        Assert.NotNull((await db.Set<OrganizationSsoTicket>().AsNoTracking()
            .SingleAsync(x => x.Id == abandonedId)).RevocationRequestedAt);
        Assert.Null((await db.Set<OrganizationSsoTicket>().AsNoTracking()
            .SingleAsync(x => x.Id == releasedId)).RevocationRequestedAt);
    }

    /// <summary>A restored role does not authorize a ticket issued across the role changes.</summary>
    /// <returns>A task representing the asynchronous operation.</returns>
    [Fact]
    public async Task SetupRejectsTicketWhenRoleChangesAndIsRestoredDuringProviderCall()
    {
        using var key = RSA.Create(2048);
        var provider = new SetupProvider();
        using var factory = CreateFactory(key, new FakeIdentityProvider { Connection = "test-connection" },
            invitationKeys: new FakeInvitationKeys(), enterpriseSsoEnabled: true, ssoSetupProvider: provider);
        using var client = CreateClient(factory);
        var ownerToken = Token(key, Guid.NewGuid().ToString("N"));
        var adminToken = Token(key, Guid.NewGuid().ToString("N"));
        using var ownerResponse = await Send(client, ownerToken, "sso-race-owner", "Race org");
        using var adminResponse = await Send(client, adminToken, "sso-race-admin", "Admin org");
        var owner = (await ownerResponse.Content.ReadFromJsonAsync<CreateOrganizationResponse>())!;
        var admin = (await adminResponse.Content.ReadFromJsonAsync<CreateOrganizationResponse>())!;
        var membershipId = Guid.NewGuid();
        await using var db = CreateContext();
        db.Memberships.Add(new Membership
        {
            Id = membershipId,
            OrganizationId = owner.OrganizationId,
            UserId = admin.UserId,
            RoleCode = RoleCodes.Admin,
            IsActive = true
        });
        await db.SaveChangesAsync();
        provider.BeforeTicket = async () =>
        {
            var membershipPath = $"/v1/memberships/{membershipId:D}";
            using var demoted = await Mutate(client, HttpMethod.Patch, membershipPath, ownerToken, owner.OrganizationId,
                "\"0\"", new ChangeMembershipRoleRequest(RoleCodes.Member));
            Assert.Equal(HttpStatusCode.OK, demoted.StatusCode);
            using var restored = await Mutate(client, HttpMethod.Patch, membershipPath, ownerToken, owner.OrganizationId,
                "\"1\"", new ChangeMembershipRoleRequest(RoleCodes.Admin));
            Assert.Equal(HttpStatusCode.OK, restored.StatusCode);
        };

        using var setup = await Mutate(client, HttpMethod.Post, $"/v1/organizations/{owner.OrganizationId:D}/sso/setup",
            adminToken, owner.OrganizationId, null, null);
        Assert.Equal(HttpStatusCode.Conflict, setup.StatusCode);
        Assert.Equal(1, provider.Revocations);
        var ticket = await db.Set<OrganizationSsoTicket>().AsNoTracking()
            .SingleAsync(x => x.OrganizationId == owner.OrganizationId);
        Assert.NotNull(ticket.RevocationRequiredAt);
        Assert.NotNull(ticket.RevocationRequestedAt);
    }

    /// <summary>A temporary role change still queues the original administrator's ticket for revocation.</summary>
    /// <returns>A task representing the asynchronous operation.</returns>
    [Fact]
    public async Task RoleChangeQueuesTicketEvenIfAdministratorIsRestored()
    {
        using var key = RSA.Create(2048);
        var provider = new SetupProvider();
        using var factory = CreateFactory(key, new FakeIdentityProvider { Connection = "test-connection" },
            invitationKeys: new FakeInvitationKeys(), enterpriseSsoEnabled: true, ssoSetupProvider: provider);
        using var client = CreateClient(factory);
        var ownerToken = Token(key, Guid.NewGuid().ToString("N"));
        var adminToken = Token(key, Guid.NewGuid().ToString("N"));
        using var ownerResponse = await Send(client, ownerToken, "sso-role-owner", "SSO owner org");
        using var adminResponse = await Send(client, adminToken, "sso-role-admin", "SSO admin org");
        var owner = (await ownerResponse.Content.ReadFromJsonAsync<CreateOrganizationResponse>())!;
        var admin = (await adminResponse.Content.ReadFromJsonAsync<CreateOrganizationResponse>())!;
        var membershipId = Guid.NewGuid();
        await using var db = CreateContext();
        db.Memberships.Add(new Membership
        {
            Id = membershipId,
            OrganizationId = owner.OrganizationId,
            UserId = admin.UserId,
            RoleCode = RoleCodes.Admin,
            IsActive = true
        });
        await db.SaveChangesAsync();
        using var setup = await Mutate(client, HttpMethod.Post, $"/v1/organizations/{owner.OrganizationId:D}/sso/setup",
            adminToken, owner.OrganizationId, null, null);
        Assert.Equal(HttpStatusCode.OK, setup.StatusCode);

        var path = $"/v1/memberships/{membershipId:D}";
        using var demoted = await Mutate(client, HttpMethod.Patch, path, ownerToken, owner.OrganizationId, "\"0\"",
            new ChangeMembershipRoleRequest(RoleCodes.Member));
        Assert.Equal(HttpStatusCode.OK, demoted.StatusCode);
        using var restored = await Mutate(client, HttpMethod.Patch, path, ownerToken, owner.OrganizationId, "\"1\"",
            new ChangeMembershipRoleRequest(RoleCodes.Admin));
        Assert.Equal(HttpStatusCode.OK, restored.StatusCode);
        var ticket = await db.Set<OrganizationSsoTicket>().AsNoTracking()
            .SingleAsync(x => x.OrganizationId == owner.OrganizationId);
        Assert.NotNull(ticket.RevocationRequiredAt);
        await using var scope = factory.Services.CreateAsyncScope();
        var store = scope.ServiceProvider.GetRequiredService<ISsoSetupStore>();
        Assert.Contains(await store.FindRevocationCandidatesAsync(100, CancellationToken.None), x => x.Id == ticket.Id);
        using var secondSetup = await Mutate(client, HttpMethod.Post, $"/v1/organizations/{owner.OrganizationId:D}/sso/setup",
            adminToken, owner.OrganizationId, null, null);
        Assert.Equal(HttpStatusCode.OK, secondSetup.StatusCode);
        using var removed = await Mutate(client, HttpMethod.Delete, path, ownerToken, owner.OrganizationId, "\"2\"", null);
        Assert.Equal(HttpStatusCode.NoContent, removed.StatusCode);
        Assert.Equal(2, await db.Set<OrganizationSsoTicket>().AsNoTracking()
            .CountAsync(x => x.OrganizationId == owner.OrganizationId && x.RevocationRequiredAt != null));
    }

    /// <summary>Archiving queues ticket revocation even when the organization is immediately restored.</summary>
    /// <returns>A task representing the asynchronous operation.</returns>
    [Fact]
    public async Task ArchiveQueuesTicketEvenIfOrganizationIsRestored()
    {
        using var key = RSA.Create(2048);
        var provider = new SetupProvider { FailRevocation = true };
        using var factory = CreateFactory(key, new FakeIdentityProvider { Connection = "test-connection" },
            invitationKeys: new FakeInvitationKeys(), enterpriseSsoEnabled: true, ssoSetupProvider: provider);
        using var client = CreateClient(factory);
        var token = Token(key, Guid.NewGuid().ToString("N"));
        using var response = await Send(client, token, "sso-archive-owner", "Archive org");
        var owner = (await response.Content.ReadFromJsonAsync<CreateOrganizationResponse>())!;
        var path = $"/v1/organizations/{owner.OrganizationId:D}";
        using var setup = await Mutate(client, HttpMethod.Post, $"{path}/sso/setup",
            token, owner.OrganizationId, null, null);
        Assert.Equal(HttpStatusCode.OK, setup.StatusCode);

        await using var db = CreateContext();
        await using var connection = new SqlConnection(Fixture.ConnectionString);
        await connection.OpenAsync();
        await using (var reject = new SqlCommand(
            "ALTER TABLE AuditRecords WITH NOCHECK ADD CONSTRAINT test_reject_sso_archive CHECK (Action <> 'organization.archived')", connection))
            await reject.ExecuteNonQueryAsync();
        try
        {
            using var failed = await Mutate(client, HttpMethod.Post, $"{path}/archive", token, owner.OrganizationId, "\"0\"", null);
            Assert.Equal(HttpStatusCode.InternalServerError, failed.StatusCode);
            Assert.Null((await db.Set<OrganizationSsoTicket>().AsNoTracking()
                .SingleAsync(x => x.OrganizationId == owner.OrganizationId)).RevocationRequiredAt);
        }
        finally
        {
            await using var cleanup = new SqlCommand("ALTER TABLE AuditRecords DROP CONSTRAINT test_reject_sso_archive", connection);
            await cleanup.ExecuteNonQueryAsync();
        }

        using var archived = await Mutate(client, HttpMethod.Post, $"{path}/archive", token, owner.OrganizationId, "\"0\"", null);
        Assert.Equal(HttpStatusCode.OK, archived.StatusCode);
        using var restored = await Mutate(client, HttpMethod.Post, $"{path}/restore", token, null, "\"1\"", null);
        Assert.Equal(HttpStatusCode.OK, restored.StatusCode);

        var ticket = await db.Set<OrganizationSsoTicket>().AsNoTracking()
            .SingleAsync(x => x.OrganizationId == owner.OrganizationId);
        Assert.NotNull(ticket.RevocationRequiredAt);
        Assert.Null(ticket.RevocationRequestedAt);
    }

    /// <summary>Ownership transfers queue tickets for both changed roles.</summary>
    /// <returns>A task representing the asynchronous operation.</returns>
    [Fact]
    public async Task OwnershipTransferQueuesBothAdministratorsTickets()
    {
        using var key = RSA.Create(2048);
        var provider = new SetupProvider { FailRevocation = true };
        using var factory = CreateFactory(key, new FakeIdentityProvider { Connection = "test-connection" },
            invitationKeys: new FakeInvitationKeys(), enterpriseSsoEnabled: true, ssoSetupProvider: provider);
        using var client = CreateClient(factory);
        var ownerToken = Token(key, Guid.NewGuid().ToString("N"));
        var targetToken = Token(key, Guid.NewGuid().ToString("N"));
        using var ownerResponse = await Send(client, ownerToken, "sso-transfer-owner", "Transfer org");
        using var targetResponse = await Send(client, targetToken, "sso-transfer-target", "Target org");
        var owner = (await ownerResponse.Content.ReadFromJsonAsync<CreateOrganizationResponse>())!;
        var target = (await targetResponse.Content.ReadFromJsonAsync<CreateOrganizationResponse>())!;
        await using var db = CreateContext();
        db.Memberships.Add(new Membership
        {
            Id = Guid.NewGuid(),
            OrganizationId = owner.OrganizationId,
            UserId = target.UserId,
            RoleCode = RoleCodes.Admin,
            IsActive = true
        });
        await db.SaveChangesAsync();
        var path = $"/v1/organizations/{owner.OrganizationId:D}";
        using var ownerSetup = await Mutate(client, HttpMethod.Post, $"{path}/sso/setup",
            ownerToken, owner.OrganizationId, null, null);
        using var targetSetup = await Mutate(client, HttpMethod.Post, $"{path}/sso/setup",
            targetToken, owner.OrganizationId, null, null);
        Assert.Equal(HttpStatusCode.OK, ownerSetup.StatusCode);
        Assert.Equal(HttpStatusCode.OK, targetSetup.StatusCode);
        using var transfer = await Mutate(client, HttpMethod.Post, $"{path}/ownership-transfers",
            ownerToken, owner.OrganizationId, "\"0\"", new TransferOwnershipRequest(target.UserId, "approved"));
        Assert.Equal(HttpStatusCode.OK, transfer.StatusCode);
        var tickets = await db.Set<OrganizationSsoTicket>().AsNoTracking()
            .Where(x => x.OrganizationId == owner.OrganizationId).ToListAsync();
        Assert.Equal(2, tickets.Count);
        Assert.All(tickets, ticket => Assert.NotNull(ticket.RevocationRequiredAt));
    }

    /// <summary>Cleanup removes only a bounded batch beyond the provider's maximum ticket and session lifetime.</summary>
    /// <returns>A task representing the asynchronous operation.</returns>
    [Fact]
    public async Task CleanupRemovesOnlyExpiredTicketsInBoundedBatches()
    {
        using var key = RSA.Create(2048);
        var provider = new SetupProvider { FailRevocation = true };
        using var factory = CreateFactory(key, new FakeIdentityProvider { Connection = "test-connection" },
            invitationKeys: new FakeInvitationKeys(), enterpriseSsoEnabled: true, ssoSetupProvider: provider);
        using var client = CreateClient(factory);
        var token = Token(key, Guid.NewGuid().ToString("N"));
        using var response = await Send(client, token, "sso-cleanup-owner", "Cleanup org");
        var owner = (await response.Content.ReadFromJsonAsync<CreateOrganizationResponse>())!;
        using var setup = await Mutate(client, HttpMethod.Post, $"/v1/organizations/{owner.OrganizationId:D}/sso/setup",
            token, owner.OrganizationId, null, null);
        Assert.Equal(HttpStatusCode.OK, setup.StatusCode);

        await using var db = CreateContext();
        var original = await db.Set<OrganizationSsoTicket>().AsNoTracking()
            .SingleAsync(x => x.OrganizationId == owner.OrganizationId);
        var databaseNow = await db.Database.SqlQueryRaw<DateTimeOffset>(
            "SELECT TODATETIMEOFFSET(SYSUTCDATETIME(), '+00:00') AS [Value]").SingleAsync();
        var oldIds = new[] { Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid() };
        var recentId = Guid.NewGuid();
        foreach (var id in oldIds.Append(recentId))
            db.Add(new OrganizationSsoTicket
            {
                Id = id,
                OrganizationId = original.OrganizationId,
                ActorUserId = original.ActorUserId,
                ProfileId = original.ProfileId,
                KeyVersion = original.KeyVersion,
                Nonce = original.Nonce,
                Ciphertext = original.Ciphertext,
                Tag = original.Tag,
                CreatedAt = databaseNow.AddDays(-7).AddMinutes(id == recentId ? 1 : -1),
                RevocationRequestedAt = id == oldIds[0] ? DateTimeOffset.UtcNow : null
            });
        await db.SaveChangesAsync();

        await using var scope = factory.Services.CreateAsyncScope();
        var store = scope.ServiceProvider.GetRequiredService<ISsoSetupStore>();
        await store.DeleteExpiredTicketsAsync(2, CancellationToken.None);
        Assert.Equal(1, await db.Set<OrganizationSsoTicket>().CountAsync(x => oldIds.Contains(x.Id)));
        Assert.True(await db.Set<OrganizationSsoTicket>().AnyAsync(x => x.Id == recentId));
        await store.DeleteExpiredTicketsAsync(2, CancellationToken.None);
        Assert.Equal(0, await db.Set<OrganizationSsoTicket>().CountAsync(x => oldIds.Contains(x.Id)));
        Assert.True(await db.Set<OrganizationSsoTicket>().AnyAsync(x => x.Id == recentId));
        Assert.True(await db.Set<OrganizationSsoTicket>().AnyAsync(x => x.Id == original.Id));
    }

    private sealed class SetupProvider : ISsoSetupProvider
    {
        public int Calls { get; private set; }
        public string? Name { get; private set; }
        public string? FoundId { get; set; }
        public bool ExistingTicket { get; private set; }
        public bool Ready { get; set; }
        public bool FailRevocation { get; set; }
        public Guid OperationId { get; private set; }
        public int Revocations { get; private set; }
        public Func<Task>? BeforeTicket { get; set; }
        /// <inheritdoc />
        public Task<bool> IsReadyAsync(InvitationConnection connection, string clientId, CancellationToken cancellationToken) => Task.FromResult(Ready);
        /// <inheritdoc />
        public Task<string?> FindConnectionIdAsync(string connectionName, CancellationToken cancellationToken)
        {
            Calls++;
            Name = connectionName;
            return Task.FromResult(FoundId);
        }
        /// <inheritdoc />
        public async Task<Uri> CreateAsync(string profileId, string connectionName, string enabledClientId, Guid operationId, CancellationToken cancellationToken)
        {
            OperationId = operationId;
            if (BeforeTicket is not null) await BeforeTicket();
            return new Uri("https://identity.example.invalid/setup?ticket=secret");
        }
        /// <inheritdoc />
        public async Task<Uri> CreateForExistingAsync(string profileId, string connectionId, Guid operationId, CancellationToken cancellationToken)
        {
            ExistingTicket = true;
            OperationId = operationId;
            if (BeforeTicket is not null) await BeforeTicket();
            return new Uri("https://identity.example.invalid/setup?ticket=secret");
        }
        /// <inheritdoc />
        public Task RevokeAsync(string profileId, Uri ticket, CancellationToken cancellationToken)
        {
            if (FailRevocation) throw new IdentityProviderUnavailableException("revocation failed");
            Revocations++;
            return Task.CompletedTask;
        }
    }
}

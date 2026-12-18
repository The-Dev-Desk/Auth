using System.Net;
using System.Text;
using Identity.Application.Identity;
using Identity.Auth0;
using Xunit;

namespace Identity.UnitTests.Auth0;

/// <summary>Verifies management-token caching, refresh, and invalidation.</summary>
public sealed class Auth0ManagementTokenProviderTests
{
    private const string Issuer = "https://identity.example.invalid/";
    private static readonly Auth0Settings Settings = new(Issuer, "client", "secret");
    private static readonly string[] expected = ["shared", "shared"];

    /// <summary>Checks cached tokens expire at the safety margin or five-minute cap.</summary>
    /// <param name="expiresIn">The provider token lifetime in seconds.</param>
    /// <param name="cacheSeconds">The expected cache lifetime in seconds.</param>
    /// <returns>A task representing the asynchronous operation.</returns>
    [Theory]
    [InlineData(60, 30)]
    [InlineData(3600, 300)]
    public async Task ReusesOnlyUntilExpiryMarginOrFiveMinuteCap(int expiresIn, int cacheSeconds)
    {
        var calls = 0;
        using var client = Client((_, _) => Task.FromResult(Json($"{{\"access_token\":\"token-{++calls}\",\"token_type\":\"Bearer\",\"expires_in\":{expiresIn}}}")));
        var clock = new TestClock();
        using var tokens = new Auth0ManagementTokenProvider(client, Settings, clock);
        Assert.Equal("token-1", await tokens.GetAsync(CancellationToken.None));
        clock.Advance(TimeSpan.FromSeconds(cacheSeconds) - TimeSpan.FromTicks(1));
        Assert.Equal("token-1", await tokens.GetAsync(CancellationToken.None));
        clock.Advance(TimeSpan.FromTicks(1));
        Assert.Equal("token-2", await tokens.GetAsync(CancellationToken.None));
        Assert.Equal(2, calls);
    }

    /// <summary>Checks missing or short token lifetimes do not result in caching.</summary>
    /// <param name="expires">The optional JSON lifetime property.</param>
    /// <returns>A task representing the asynchronous operation.</returns>
    [Theory]
    [InlineData("")]
    [InlineData(",\"expires_in\":30")]
    public async Task MissingOrShortLifetimeIsNotCached(string expires)
    {
        var calls = 0;
        using var client = Client((_, _) => Task.FromResult(Json($"{{\"access_token\":\"token-{++calls}\",\"token_type\":\"Bearer\"{expires}}}")));
        using var tokens = new Auth0ManagementTokenProvider(client, Settings, new TestClock());
        Assert.NotEqual(await tokens.GetAsync(CancellationToken.None), await tokens.GetAsync(CancellationToken.None));
        Assert.Equal(2, calls);
    }

    /// <summary>Checks concurrent callers share refresh and waiter cancellation does not cancel it.</summary>
    /// <returns>A task representing the asynchronous operation.</returns>
    [Fact]
    public async Task ConcurrentRefreshIsSharedAndCanceledWaiterDoesNotCancelRefresh()
    {
        var calls = 0;
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var client = Client(async (_, ct) =>
        {
            Interlocked.Increment(ref calls);
            started.SetResult();
            await release.Task.WaitAsync(ct);
            return Json("""{"access_token":"shared","token_type":"Bearer","expires_in":3600}""");
        });
        using var tokens = new Auth0ManagementTokenProvider(client, Settings, new TestClock());
        var first = tokens.GetAsync(CancellationToken.None);
        await started.Task;
        var second = tokens.GetAsync(CancellationToken.None);
        using var cancellation = new CancellationTokenSource();
        var canceled = tokens.GetAsync(cancellation.Token);
        cancellation.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => canceled);
        release.SetResult();
        Assert.Equal(expected, await Task.WhenAll(first, second));
        Assert.Equal(1, calls);
    }

    /// <summary>Checks stale invalidation preserves newer tokens and expired tokens are rejected.</summary>
    /// <returns>A task representing the asynchronous operation.</returns>
    [Fact]
    public async Task InvalidationDoesNotRemoveANewerTokenAndExpiredTokensFailClosed()
    {
        var calls = 0;
        using var client = Client((_, _) => Task.FromResult(Json(++calls switch
        {
            1 => """{"access_token":"old","token_type":"Bearer","expires_in":60}""",
            2 => """{"access_token":"new","token_type":"Bearer","expires_in":60}""",
            _ => """{"access_token":"expired","token_type":"Bearer","expires_in":0}"""
        })));
        using var tokens = new Auth0ManagementTokenProvider(client, Settings, new TestClock());
        Assert.Equal("old", await tokens.GetAsync(CancellationToken.None));
        tokens.Invalidate("old");
        Assert.Equal("new", await tokens.GetAsync(CancellationToken.None));
        tokens.Invalidate("old");
        Assert.Equal("new", await tokens.GetAsync(CancellationToken.None));
        tokens.Invalidate("new");
        await Assert.ThrowsAsync<IdentityProviderUnavailableException>(() => tokens.GetAsync(CancellationToken.None));
        Assert.Equal(3, calls);
    }

    /// <summary>Checks tokens expiring during retrieval are rejected and later refresh can succeed.</summary>
    /// <returns>A task representing the asynchronous operation.</returns>
    [Fact]
    public async Task RejectsTokenThatExpiresDuringRequestAndAllowsSubsequentRefresh()
    {
        var clock = new TestClock();
        var calls = 0;
        using var client = Client((_, _) =>
        {
            calls++;
            if (calls == 1) clock.Advance(TimeSpan.FromSeconds(60));

            return Task.FromResult(Json("""{"access_token":"token","token_type":"Bearer","expires_in":60}"""));
        });
        using var tokens = new Auth0ManagementTokenProvider(client, Settings, clock);
        await Assert.ThrowsAsync<IdentityProviderUnavailableException>(() => tokens.GetAsync(CancellationToken.None));
        Assert.Equal("token", await tokens.GetAsync(CancellationToken.None));
        Assert.Equal(2, calls);
    }

    private static HttpResponseMessage Json(string content) => new(HttpStatusCode.OK) { Content = new StringContent(content, Encoding.UTF8, "application/json") };
    private static HttpClient Client(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> send) => new(new Handler(send)) { BaseAddress = new Uri(Issuer) };
    private sealed class Handler(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> send) : HttpMessageHandler
    {
        /// <inheritdoc />
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) => send(request, cancellationToken);
    }

    private sealed class TestClock : TimeProvider
    {
        private long ticks;
        /// <inheritdoc />
        public override long TimestampFrequency => TimeSpan.TicksPerSecond;
        /// <inheritdoc />
        public override long GetTimestamp() => ticks;
        /// <summary>Advances the simulated monotonic clock.</summary>
        /// <param name="value">The amount by which to advance.</param>
        public void Advance(TimeSpan value) => ticks += value.Ticks;
    }
}

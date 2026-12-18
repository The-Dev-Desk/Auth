using Identity.Infrastructure.Persistence.Idempotency;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace Identity.IntegrationTests.Features.Onboarding;

/// <summary>Exercises the shared verification resend quota.</summary>
/// <param name="fixture">The test fixture.</param>
[Collection(DatabaseCollection.Name)]
public sealed class VerificationResendHttpTests(DatabaseFixture fixture) : HttpTestBase(fixture)
{
    /// <summary>Checks that the existing restricted API database role can enforce the quota.</summary>
    /// <returns>A task representing the asynchronous operation.</returns>
    [Fact]
    public async Task SharedLimiterWorksWithApiRuntimePermissions()
    {
        await using var first = CreateContext();
        await using var second = CreateContext();
        await first.Database.OpenConnectionAsync();
        await second.Database.OpenConnectionAsync();
        await first.Database.ExecuteSqlRawAsync("EXECUTE AS USER = 'identity_api_test'");
        try
        {
            await second.Database.ExecuteSqlRawAsync("EXECUTE AS USER = 'identity_api_test'");
            try
            {
                var subject = Guid.NewGuid().ToString("N");
                var attempts = await Task.WhenAll(
                    new VerificationResendLimiter(first).TryAcquireAsync(Issuer, subject, CancellationToken.None),
                    new VerificationResendLimiter(second).TryAcquireAsync(Issuer, subject, CancellationToken.None));
                Assert.All(attempts, attempt => Assert.True(attempt.Allowed));
                var limited = await new VerificationResendLimiter(first).TryAcquireAsync(Issuer, subject, CancellationToken.None);
                Assert.False(limited.Allowed);
                Assert.InRange(limited.RetryAfterSeconds, 1, 600);
            }
            finally { await second.Database.ExecuteSqlRawAsync("REVERT"); }
        }
        finally { await first.Database.ExecuteSqlRawAsync("REVERT"); }
    }

    /// <summary>Checks that distinct accounts cannot exceed the shared provider budget.</summary>
    /// <returns>A task representing the asynchronous operation.</returns>
    [Fact]
    public async Task ProviderBudgetIsSharedAcrossDistinctAccountsAndHosts()
    {
        await using var cleanup = CreateContext();
        await cleanup.IdempotencyRecords.Where(x => x.Operation == "verification-email-global").ExecuteDeleteAsync();
        var secondsIntoWindow = await cleanup.Database.SqlQueryRaw<int>(
            "SELECT CAST(DATEDIFF_BIG(second, '20000101', SYSUTCDATETIME()) % 600 AS int) AS [Value]").SingleAsync();
        if (secondsIntoWindow >= 580)
            await Task.Delay(TimeSpan.FromSeconds(601 - secondsIntoWindow));
        try
        {
            var results = new List<bool>();
            for (var batch = 0; batch < 11; batch++)
            {
                var attempts = Enumerable.Range(0, 10).Select(async _ =>
                {
                    await using var context = CreateContext();
                    return (await new VerificationResendLimiter(context).TryAcquireAsync(
                        Issuer, Guid.NewGuid().ToString("N"), CancellationToken.None)).Allowed;
                });
                results.AddRange(await Task.WhenAll(attempts));
            }
            Assert.Equal(100, results.Count(x => x));
            Assert.Equal(10, results.Count(x => !x));
        }
        finally
        {
            await cleanup.IdempotencyRecords.Where(x => x.Operation == "verification-email-global").ExecuteDeleteAsync();
        }
    }
}

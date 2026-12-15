using Identity.Infrastructure.Persistence.Operations;
using Xunit;

namespace Identity.UnitTests.Operations;

/// <summary>Verifies development deletion journals retain pending and committed intents.</summary>
public sealed class LocalDeletionJournalTests
{
    /// <summary>Persists idempotent operations and rejects conflicting or missing intents.</summary>
    [Fact]
    public void RecordsPendingAndCommittedOperations()
    {
        var path = Path.Combine(Path.GetTempPath(), $"identity-journal-{Guid.NewGuid():N}");
        try
        {
            var journal = new LocalDeletionJournal(path);
            Assert.Throws<FileNotFoundException>(() => journal.Read());
            journal.Initialize();
            Assert.Throws<IOException>(() => journal.Initialize());
            var operation = Guid.NewGuid();
            var target = Guid.NewGuid();
            journal.Begin(operation, "user", target);
            journal.Begin(operation, "user", target);
            Assert.Equal("pending", Assert.Single(new LocalDeletionJournal(path).Read()).Phase);
            Assert.Throws<InvalidDataException>(() => journal.Commit(operation, "user", Guid.NewGuid()));
            Assert.Throws<InvalidDataException>(() => journal.Commit(Guid.NewGuid(), "user", target));
            journal.Commit(operation, "user", target);
            journal.Commit(operation, "user", target);
            Assert.Equal("committed", Assert.Single(journal.Read()).Phase);
            Assert.Throws<InvalidDataException>(() => journal.Begin(operation, "user", target));
            Assert.Throws<InvalidDataException>(() => journal.Cancel(operation, "user", target));
            var cancelled = Guid.NewGuid();
            journal.Begin(cancelled, "organization", target);
            journal.Cancel(cancelled, "organization", target);
            journal.Cancel(cancelled, "organization", target);
            Assert.Equal("cancelled", journal.Read().Single(x => x.OperationId == cancelled).Phase);
            Assert.Throws<InvalidDataException>(() => journal.Commit(cancelled, "organization", target));
        }
        finally
        {
            File.Delete(path);
        }
    }

    /// <summary>Refuses a truncated journal rather than silently losing deletion intents.</summary>
    [Fact]
    public void RejectsTruncatedJournal()
    {
        var path = Path.Combine(Path.GetTempPath(), $"identity-journal-{Guid.NewGuid():N}");
        try
        {
            var journal = new LocalDeletionJournal(path);
            journal.Initialize();
            File.AppendAllText(path, "{\"OperationId\":");
            Assert.Throws<InvalidDataException>(() => journal.Read());
            Assert.Throws<InvalidDataException>(() => journal.Begin(Guid.NewGuid(), "organization", Guid.NewGuid()));
        }
        finally
        {
            File.Delete(path);
        }
    }

    /// <summary>Rejects pending operations and restored data until committed deletions have been reconciled.</summary>
    [Fact]
    public async Task RecoveryRejectsPendingOrUnappliedDeletions()
    {
        var path = Path.Combine(Path.GetTempPath(), $"identity-journal-{Guid.NewGuid():N}");
        try
        {
            var journal = new LocalDeletionJournal(path);
            journal.Initialize();
            var operation = Guid.NewGuid();
            var resource = Guid.NewGuid();
            journal.Begin(operation, "user", resource);
            var guard = new LocalDeletionRecoveryGuard(journal);
            var checks = 0;
            Task<bool> IsApplied(LocalDeletionOperation _, CancellationToken __)
            {
                checks++;
                return Task.FromResult(false);
            }

            await Assert.ThrowsAsync<InvalidOperationException>(() => guard.EnsureSafeAsync(IsApplied, CancellationToken.None));
            Assert.Equal(0, checks);
            journal.Commit(operation, "user", resource);
            await Assert.ThrowsAsync<InvalidOperationException>(() => guard.EnsureSafeAsync(IsApplied, CancellationToken.None));
            Assert.Equal(1, checks);
            await guard.EnsureSafeAsync((entry, _) => Task.FromResult(entry.ResourceId == resource), CancellationToken.None);
            var cancelled = Guid.NewGuid();
            var cancelledResource = Guid.NewGuid();
            journal.Begin(cancelled, "organization", cancelledResource);
            journal.Cancel(cancelled, "organization", cancelledResource);
            await guard.EnsureSafeAsync((entry, _) => Task.FromResult(entry.ResourceId == resource), CancellationToken.None);
        }
        finally
        {
            File.Delete(path);
        }
    }
}

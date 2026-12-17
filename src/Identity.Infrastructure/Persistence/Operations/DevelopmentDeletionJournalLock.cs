using System.Diagnostics;

namespace Identity.Infrastructure.Persistence.Operations;

/// <summary>Coordinates exclusive access to the development deletion journal.</summary>
internal static class DevelopmentDeletionJournalLock
{
    /// <summary>Acquires the journal lock, retrying transient sharing conflicts.</summary>
    /// <param name="journalPath">The journal path used to derive the lock path.</param>
    /// <param name="cancellationToken">A token for cancelling the operation.</param>
    /// <returns>The open lock stream, which the caller must dispose.</returns>
    internal static async Task<FileStream> AcquireAsync(string journalPath, CancellationToken cancellationToken)
    {
        var elapsed = Stopwatch.StartNew();
        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                return new FileStream(journalPath + ".lock", FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
            }
            catch (IOException exception) when ((exception.HResult & 0xffff) is 11 or 32 or 33)
            {
                if (elapsed.Elapsed >= TimeSpan.FromSeconds(60))
                    throw new IOException("Timed out acquiring the development deletion journal lock.", exception);
                await Task.Delay(TimeSpan.FromMilliseconds(100), cancellationToken);
            }
        }
    }
}

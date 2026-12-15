using System.Diagnostics;

namespace Identity.Infrastructure.Persistence.Operations;

internal static class DevelopmentDeletionJournalLock
{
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

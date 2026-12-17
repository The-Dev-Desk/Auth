using System.Text;

namespace Identity.Infrastructure.Persistence.Operations;

/// <summary>Holds the local per-user development deletion enrollment while a host is running.</summary>
public sealed class DevelopmentDeletionEnrollment : IDisposable
{
    private const string SentinelContents = "Identity.DevelopmentDeletionEnrollment.v1\n";
    private readonly FileStream hostLock;
    private readonly bool exclusive;
    private bool disposed;

    private DevelopmentDeletionEnrollment(FileStream hostLock, string journalPath, bool enrolled, bool exclusive)
    {
        this.hostLock = hostLock;
        JournalPath = journalPath;
        IsEnrolled = enrolled;
        this.exclusive = exclusive;
    }

    /// <summary>Gets whether this user is enrolled in local development deletion.</summary>
    public bool IsEnrolled { get; }

    /// <summary>Gets the fixed journal location.</summary>
    public string JournalPath { get; }

    /// <summary>Whether this active handle excludes every other enrolled host.</summary>
    public bool HasExclusiveHostLock => exclusive && !disposed;

    /// <summary>Gets whether the enrollment handle is still active.</summary>
    internal bool IsActive => !disposed;

    /// <summary>Acquires the enrollment lock and checks enrollment for this host.</summary>
    /// <param name="isDevelopment">Whether the host environment is Development.</param>
    /// <returns>The enrollment handle, which must be held until the host stops.</returns>
    public static DevelopmentDeletionEnrollment OpenHost(bool isDevelopment) => OpenHost(Root(), isDevelopment);

    /// <summary>Excludes other hosts for a non-exposing recovery stage.</summary>
    /// <param name="isDevelopment">Whether the host environment is Development.</param>
    /// <returns>An exclusive handle that must be held throughout recovery and verification.</returns>
    public static DevelopmentDeletionEnrollment OpenExclusiveHost(bool isDevelopment) => OpenExclusiveHost(Root(), isDevelopment);

    /// <summary>Explicitly enrolls this user; never replaces existing enrollment or journal data.</summary>
    /// <param name="isDevelopment">Whether the command environment is Development.</param>
    public static void Initialize(bool isDevelopment) => Initialize(Root(), isDevelopment);

    /// <summary>Opens a host enrollment at the specified root.</summary>
    /// <param name="root">The enrollment directory.</param>
    /// <param name="isDevelopment">Whether the host environment is Development.</param>
    /// <returns>The enrollment handle.</returns>
    internal static DevelopmentDeletionEnrollment OpenHost(string root, bool isDevelopment) => Open(root, isDevelopment, false);

    /// <summary>Opens an exclusive host enrollment at the specified root.</summary>
    /// <param name="root">The enrollment directory.</param>
    /// <param name="isDevelopment">Whether the host environment is Development.</param>
    /// <returns>The exclusive enrollment handle.</returns>
    internal static DevelopmentDeletionEnrollment OpenExclusiveHost(string root, bool isDevelopment) => Open(root, isDevelopment, true);

    private static DevelopmentDeletionEnrollment Open(string root, bool isDevelopment, bool exclusive)
    {
        Directory.CreateDirectory(root);
        var hostLock = new FileStream(Path.Combine(root, "enrollment.lock"), FileMode.OpenOrCreate,
            FileAccess.ReadWrite, exclusive ? FileShare.None : FileShare.ReadWrite);
        try
        {
            var sentinelPath = Path.Combine(root, "enrollment.v1");
            var journalPath = Path.Combine(root, "journal.v1");
            string sentinel;
            try { sentinel = File.ReadAllText(sentinelPath, Encoding.UTF8); }
            catch (FileNotFoundException)
            {
                try
                {
                    using var orphan = new FileStream(journalPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
                }
                catch (FileNotFoundException)
                {
                    return new DevelopmentDeletionEnrollment(hostLock, journalPath, false, exclusive);
                }
                throw new InvalidDataException("A deletion journal exists without its enrollment sentinel.");
            }
            if (sentinel != SentinelContents)
                throw new InvalidDataException("The development deletion enrollment sentinel is invalid.");
            if (!isDevelopment)
                throw new InvalidOperationException("Development deletion enrollment forbids starting outside Development.");
            _ = new LocalDeletionJournal(journalPath).Read();
            return new DevelopmentDeletionEnrollment(hostLock, journalPath, true, exclusive);
        }
        catch
        {
            hostLock.Dispose();
            throw;
        }
    }

    /// <summary>Initializes enrollment and its journal at the specified root.</summary>
    /// <param name="root">The enrollment directory.</param>
    /// <param name="isDevelopment">Whether the command environment is Development.</param>
    internal static void Initialize(string root, bool isDevelopment)
    {
        if (!isDevelopment)
            throw new InvalidOperationException("Development deletion enrollment requires Development.");
        Directory.CreateDirectory(root);
        using var coordination = new FileStream(Path.Combine(root, "enrollment.lock"), FileMode.OpenOrCreate,
            FileAccess.ReadWrite, FileShare.None);
        using (var sentinel = new FileStream(Path.Combine(root, "enrollment.v1"), FileMode.CreateNew,
            FileAccess.Write, FileShare.None))
        {
            sentinel.Write(Encoding.UTF8.GetBytes(SentinelContents));
            sentinel.Flush(true);
        }
        new LocalDeletionJournal(Path.Combine(root, "journal.v1")).Initialize();
    }

    /// <inheritdoc />
    public void Dispose()
    {
        disposed = true;
        hostLock.Dispose();
    }

    private static string Root()
    {
        var profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        if (string.IsNullOrWhiteSpace(profile) || !Path.IsPathFullyQualified(profile))
            throw new InvalidOperationException("A local user profile is required for development deletion enrollment.");
        return Path.Combine(profile, ".identity", "development-deletion");
    }
}

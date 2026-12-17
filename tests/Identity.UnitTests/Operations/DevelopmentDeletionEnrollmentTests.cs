using System.Diagnostics;
using System.Runtime.Versioning;
using System.Text;
using Identity.Infrastructure.Persistence.Operations;
using Xunit;

namespace Identity.UnitTests.Operations;

/// <summary>Exercises the local enrollment sentinel without using the current user's profile.</summary>
public sealed class DevelopmentDeletionEnrollmentTests
{
    /// <summary>Enrollment is explicit, excludes running hosts, and survives feature switches.</summary>
    [Fact]
    public void EnrollmentRequiresStoppedHostsAndRejectsOtherEnvironments()
    {
        var root = Path.GetFullPath($"identity-enrollment-{Guid.NewGuid():N}");
        try
        {
            using (var host = DevelopmentDeletionEnrollment.OpenHost(root, true))
            {
                Assert.False(host.IsEnrolled);
                Assert.Throws<IOException>(() => DevelopmentDeletionEnrollment.Initialize(root, true));
            }
            Assert.Throws<InvalidOperationException>(() => DevelopmentDeletionEnrollment.Initialize(root, false));
            DevelopmentDeletionEnrollment.Initialize(root, true);
            using (var first = DevelopmentDeletionEnrollment.OpenHost(root, true))
            using (var second = DevelopmentDeletionEnrollment.OpenHost(root, true))
            {
                Assert.True(first.IsEnrolled);
                Assert.Equal(first.JournalPath, second.JournalPath);
                Assert.Throws<InvalidOperationException>(() => DevelopmentDeletionEnrollment.OpenHost(root, false));
            }
            Assert.Throws<IOException>(() => DevelopmentDeletionEnrollment.Initialize(root, true));
        }
        finally { if (Directory.Exists(root)) Directory.Delete(root, true); }
    }

    /// <summary>Recovery holds an exclusive enrollment lock against every other host.</summary>
    [Fact]
    public void RecoveryExcludesRunningAndStartingHosts()
    {
        var root = Path.GetFullPath($"identity-enrollment-{Guid.NewGuid():N}");
        try
        {
            DevelopmentDeletionEnrollment.Initialize(root, true);
            using (var host = DevelopmentDeletionEnrollment.OpenHost(root, true))
                Assert.Throws<IOException>(() => DevelopmentDeletionEnrollment.OpenExclusiveHost(root, true));
            using (var recovery = DevelopmentDeletionEnrollment.OpenExclusiveHost(root, true))
            {
                Assert.True(recovery.HasExclusiveHostLock);
                Assert.Throws<IOException>(() => DevelopmentDeletionEnrollment.OpenHost(root, true));
                Assert.Throws<IOException>(() => DevelopmentDeletionEnrollment.OpenExclusiveHost(root, true));
            }
            using var restarted = DevelopmentDeletionEnrollment.OpenHost(root, true);
            Assert.False(restarted.HasExclusiveHostLock);
        }
        finally { if (Directory.Exists(root)) Directory.Delete(root, true); }
    }

    /// <summary>A crashed process releases host and worker-style byte-range locks.</summary>
    /// <returns>A task representing the asynchronous operation.</returns>
    [Fact]
    [SupportedOSPlatform("windows")]
    public async Task ProcessExitReleasesEnrollmentLock()
    {
        if (!OperatingSystem.IsWindows()) return;
        var root = Path.GetFullPath($"identity-enrollment-{Guid.NewGuid():N}");
        try
        {
            DevelopmentDeletionEnrollment.Initialize(root, true);
            var path = Convert.ToBase64String(Encoding.UTF8.GetBytes(Path.Combine(root, "enrollment.lock")));
            var marker = Path.Combine(root, "worker.held");
            var markerPath = Convert.ToBase64String(Encoding.UTF8.GetBytes(marker));
            var script = $"$p=[Text.Encoding]::UTF8.GetString([Convert]::FromBase64String('{path}')); " +
                $"$m=[Text.Encoding]::UTF8.GetString([Convert]::FromBase64String('{markerPath}')); " +
                "$f=[IO.FileStream]::new($p,[IO.FileMode]::Open,[IO.FileAccess]::ReadWrite,[IO.FileShare]::ReadWrite); " +
                "$w=[IO.FileStream]::new($m,[IO.FileMode]::OpenOrCreate,[IO.FileAccess]::ReadWrite,[IO.FileShare]::ReadWrite); $w.Lock(0,1); " +
                "[Console]::Out.WriteLine('ready'); [Console]::In.ReadLine() | Out-Null; [Environment]::Exit(17)";
            var start = new ProcessStartInfo("powershell.exe")
            {
                UseShellExecute = false,
                RedirectStandardInput = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true
            };
            start.ArgumentList.Add("-NoProfile");
            start.ArgumentList.Add("-NonInteractive");
            start.ArgumentList.Add("-EncodedCommand");
            start.ArgumentList.Add(Convert.ToBase64String(Encoding.Unicode.GetBytes(script)));
            using var child = Process.Start(start)!;
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
            try
            {
                Assert.Equal("ready", await child.StandardOutput.ReadLineAsync(timeout.Token));
                Assert.Throws<IOException>(() => DevelopmentDeletionEnrollment.OpenExclusiveHost(root, true));
                using var other = new FileStream(marker, FileMode.Open, FileAccess.ReadWrite, FileShare.ReadWrite);
                Assert.Throws<IOException>(() => other.Lock(0, 1));
            }
            finally
            {
                child.StandardInput.Close();
                await child.WaitForExitAsync(timeout.Token);
            }
            Assert.Equal(17, child.ExitCode);
            using var recovery = DevelopmentDeletionEnrollment.OpenExclusiveHost(root, true);
            Assert.True(recovery.HasExclusiveHostLock);
            using var afterExit = new FileStream(marker, FileMode.Open, FileAccess.ReadWrite, FileShare.ReadWrite);
            afterExit.Lock(0, 1);
            afterExit.Unlock(0, 1);
        }
        finally { if (Directory.Exists(root)) Directory.Delete(root, true); }
    }

    /// <summary>A lost journal or a lost sentinel alone cannot silently disable enrollment.</summary>
    [Fact]
    public void MissingOrInvalidEvidenceFailsClosed()
    {
        var root = Path.GetFullPath($"identity-enrollment-{Guid.NewGuid():N}");
        try
        {
            DevelopmentDeletionEnrollment.Initialize(root, true);
            File.Delete(Path.Combine(root, "journal.v1"));
            Assert.Throws<FileNotFoundException>(() => DevelopmentDeletionEnrollment.OpenHost(root, true));
            Assert.Throws<IOException>(() => DevelopmentDeletionEnrollment.Initialize(root, true));
        }
        finally { if (Directory.Exists(root)) Directory.Delete(root, true); }

        root = Path.GetFullPath($"identity-enrollment-{Guid.NewGuid():N}");
        try
        {
            DevelopmentDeletionEnrollment.Initialize(root, true);
            File.Delete(Path.Combine(root, "enrollment.v1"));
            Assert.Throws<InvalidDataException>(() => DevelopmentDeletionEnrollment.OpenHost(root, true));
        }
        finally { if (Directory.Exists(root)) Directory.Delete(root, true); }
    }

    /// <summary>Development deletion accepts only direct loopback SQL targets.</summary>
    [Fact]
    public void RejectsRemoteSqlConnections()
    {
        Assert.Equal("Server=127.0.0.1,1433;Database=test",
            DevelopmentDeletionRuntime.ValidateLocalConnection("Server=127.0.0.1,1433;Database=test"));
        Assert.Throws<InvalidOperationException>(() =>
            DevelopmentDeletionRuntime.ValidateLocalConnection("Server=remote.example;Database=test"));
        Assert.Throws<InvalidOperationException>(() =>
            DevelopmentDeletionRuntime.ValidateLocalConnection("Server=localhost;Failover Partner=remote.example;Database=test"));
    }
}

using Microsoft.Extensions.Time.Testing;
using NetWatchr.Core.Diagnostics;

namespace NetWatchr.Platform.Tests;

public sealed class AppPathsTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void DataNeverLivesInVelopacksInstallFolder(bool dev)
    {
        AppPaths paths = AppPaths.ForCurrentUser(dev);
        string install = AppPaths.InstallRoot + Path.DirectorySeparatorChar;
        paths.Root.Should().NotStartWith(install);
        paths.Logs.Should().NotStartWith(install);
        paths.Settings.Should().NotStartWith(install);
    }

    [Fact]
    public void DevCopiesAndTheInstalledCopyKeepSeparateData() =>
        AppPaths.ForCurrentUser(dev: true).Root.Should().NotBe(AppPaths.ForCurrentUser(dev: false).Root);
}

public sealed class FileDiagSinkTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "NetWatchr.Tests", Guid.NewGuid().ToString("N"));
    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 13, 2, 30, 0, TimeSpan.Zero));

    [Fact]
    public void LinesAreStampedInUtcWithLevelAndScope()
    {
        using (var sink = new FileDiagSink(_folder, 5_000_000, _time))
        {
            sink.Write(DiagLevel.Warn, "Updates", "first");
            sink.Write(DiagLevel.Info, "App", "second");
        }
        File.ReadAllLines(Path.Combine(_folder, "netwatchr.log")).Should().Equal(
            "2026-12-13 02:30:00.000Z [WARN] Updates: first",
            "2026-12-13 02:30:00.000Z [INFO] App: second");
    }

    [Fact]
    public void TheLogRollsOverAtItsSizeLimit()
    {
        using (var sink = new FileDiagSink(_folder, 200, _time))
        {
            for (int i = 0; i < 20; i++)
                sink.Write(DiagLevel.Info, "App", "line " + i);
        }
        File.Exists(Path.Combine(_folder, "netwatchr.1.log")).Should().BeTrue();
        new FileInfo(Path.Combine(_folder, "netwatchr.log")).Length.Should().BeLessThan(400);
    }

    public void Dispose()
    {
        if (Directory.Exists(_folder))
            Directory.Delete(_folder, recursive: true);
    }
}

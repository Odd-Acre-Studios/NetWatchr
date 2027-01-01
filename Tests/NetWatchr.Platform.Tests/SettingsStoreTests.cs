using Microsoft.Extensions.Time.Testing;
using NetWatchr.Core.Settings;

namespace NetWatchr.Platform.Tests;

/// <summary>The settings file on disk, damaged ones above all: they're kept, never quietly replaced (2027-01-01).</summary>
public sealed class SettingsStoreTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "NetWatchr.Tests", Guid.NewGuid().ToString("N"));
    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2027, 1, 1, 16, 9, 5, TimeSpan.Zero));

    public SettingsStoreTests() => Directory.CreateDirectory(_folder);

    private string File_ => Path.Combine(_folder, "settings.json");

    private SettingsStore Store() => new(File_, _time);

    [Fact]
    public void SettingsComeBackAsSavedAndAFirstRunIsNoProblem()
    {
        SettingsStore store = Store();
        store.Load().Should().Be(AppSettings.Default);
        store.Problem.Should().BeNull("there was nothing to read");
        store.Save(new AppSettings { ProcessListWidth = 420 }).Should().BeTrue();

        SettingsStore again = Store();
        again.Load().ProcessListWidth.Should().Be(420);
        again.Problem.Should().BeNull();
    }

    /// <summary><b>What breaks if this fails:</b> one bad character, and the next save wipes every setting for good.</summary>
    [Theory]
    [InlineData("{ \"gameFolders\": [\"E:\\\\code\\\\games\"")]
    [InlineData("")]
    [InlineData("null")]
    [InlineData("{ \"processListWidth\": \"wide\" }")]
    public void ADamagedFileIsKeptBesideTheNewOne(string damaged)
    {
        File.WriteAllText(File_, damaged);
        SettingsStore store = Store();
        store.Load().Should().Be(AppSettings.Default);

        string kept = Path.Combine(_folder, "settings.json.unreadable-20270101-160905Z");
        store.Problem.Should().Be(new SettingsProblem(kept));
        store.Save(new AppSettings { ProcessListWidth = 420 }).Should().BeTrue();
        File.ReadAllText(kept).Should().Be(damaged);
        Store().Load().ProcessListWidth.Should().Be(420);
    }

    /// <summary><b>What breaks if this fails:</b> good settings another program holds open are overwritten with the defaults.</summary>
    [Fact]
    public void AFileThatCantBeReadOrMovedIsNeverOverwritten()
    {
        if (!OperatingSystem.IsWindows())
            return; // elsewhere an open file doesn't stop others
        Store().Save(new AppSettings { ProcessListWidth = 420 });
        SettingsStore store = Store();
        using (new FileStream(File_, FileMode.Open, FileAccess.Read, FileShare.None))
            store.Load().Should().Be(AppSettings.Default);

        store.Problem.Should().Be(new SettingsProblem(null));
        store.Save(new AppSettings { ProcessListWidth = 500 }).Should().BeFalse();
        Store().Load().ProcessListWidth.Should().Be(420);
    }

    public void Dispose() => Directory.Delete(_folder, recursive: true);
}

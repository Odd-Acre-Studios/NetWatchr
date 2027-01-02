namespace NetWatchr.Platform.Tests;

/// <summary><b>What breaks if these fail:</b> a release that doesn't mind <c>-saveFolder</c> is played over somebody's own saves, and nobody is told.</summary>
public sealed class PlayersSavesTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "NetWatchr.Tests", Guid.NewGuid().ToString("N"));

    private string Saves => Path.Combine(_root, "saves");

    private string Kept => Path.Combine(_root, "kept");

    public PlayersSavesTests()
    {
        Directory.CreateDirectory(Path.Combine(Saves, "slots"));
        File.WriteAllText(Path.Combine(Saves, "slots", "one.json"), "forty hours");
    }

    [Fact]
    public void UntouchedSavesAreNoProblemAndTheirCopyGoes()
    {
        using (PlayersSaves watch = new(Saves, Kept))
        {
            File.WriteAllText(Path.Combine(Saves, "Player.log"), "Unity's own");
            File.Exists(Path.Combine(Kept, "slots", "one.json")).Should().BeTrue();
            watch.Problem().Should().BeNull();
        }
        Directory.Exists(Kept).Should().BeFalse();
    }

    [Theory]
    [InlineData("slots/one.json")]
    [InlineData("new.json")]
    public void AChangedFileIsNamedAndWhatWasThereIsKept(string file)
    {
        using (PlayersSaves watch = new(Saves, Kept))
        {
            File.WriteAllText(Path.Combine(Saves, file), "a robot's");
            watch.Problem().Should().Contain(Path.GetFileName(file)).And.Contain(Kept);
        }
        File.ReadAllText(Path.Combine(Kept, "slots", "one.json")).Should().Be("forty hours");
    }

    [Fact]
    public void ADeletedFileIsAProblemToo()
    {
        using PlayersSaves watch = new(Saves, Kept);
        File.Delete(Path.Combine(Saves, "slots", "one.json"));
        watch.Problem().Should().Contain("one.json");
    }

    [Fact]
    public void AGameNobodyHasPlayedYetIsFine()
    {
        using PlayersSaves watch = new(Path.Combine(_root, "none"), Kept);
        watch.Problem().Should().BeNull();
    }

    public void Dispose() => Directory.Delete(_root, recursive: true);
}

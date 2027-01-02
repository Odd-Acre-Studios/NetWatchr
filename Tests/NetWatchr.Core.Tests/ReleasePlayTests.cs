using System.Text.Json;
using NetWatchr.Core.Driving;
using NetWatchr.Core.Games;

namespace NetWatchr.Core.Tests;

/// <summary><b>What breaks if these fail:</b> a release can't be played before it ships, or steps that mean nothing in one only fail halfway.</summary>
public sealed class ReleasePlayTests
{
    [Theory]
    [InlineData("click \"Play\"; hold key w; shot", null)]
    [InlineData("see \"Play\"; money.give amount=5", "no F1 commands")]
    [InlineData("wait ui.opened screen=title", "with see or gone")]
    [InlineData("server place.go room=2", "no F1 commands")]
    public void StepsThatNeedTheGamesHelpAreRefused(string steps, string? problem)
    {
        if (problem is null)
            ReleasePlay.Problem(DriveScript.Parse(steps)).Should().BeNull();
        else
            ReleasePlay.Problem(DriveScript.Parse(steps)).Should().Contain(problem);
    }

    [Fact]
    public void UnitysListsGetTheKitAtTheirEndAndKeepTheRest()
    {
        using JsonDocument assemblies = JsonDocument.Parse(ReleasePlay.WithAssembly("""{"names":["Game.dll"],"types":[16]}"""));
        assemblies.RootElement.GetProperty("names").EnumerateArray().Select(each => each.GetString()).Should().Equal("Game.dll", "OddAcre.NetWatchr.Kit.dll");
        assemblies.RootElement.GetProperty("types").EnumerateArray().Select(each => each.GetInt32()).Should().Equal(16, 16);
        using JsonDocument starts = JsonDocument.Parse(ReleasePlay.WithStarts("""{"root":[{"methodName":"Begin","loadTypes":0}]}"""));
        starts.RootElement.GetProperty("root").EnumerateArray().Select(each => each.GetProperty("methodName").GetString() + " " + each.GetProperty("loadTypes").GetInt32())
            .Should().Equal("Begin 0", "HushFirst 4", "Begin 1");
    }

    [Fact]
    public void AReleaseNeedsNoKitOfItsOwnAndRunsFromItsCopy()
    {
        GameProject game = new("G", "Example", "Odd Acre", "0.1.0", "6000.7.0f1", false);
        DriveRules.Problem(game).Should().Contain("kit install");
        DriveRules.Problem(game, isRelease: true).Should().BeNull();
        ProcessSpec spec = UnityRules.Driven(game, new DrivePlan(DriveScript.Parse("wait 1")) { ReleaseFolder = Path.Combine("R", "release") }, "R");
        spec.Executable.Should().Be(Path.Combine("R", "release", "Example.exe"));
        spec.Arguments.Should().Contain("-saveFolder");
    }
}

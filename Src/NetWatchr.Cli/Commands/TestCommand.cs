using System.ComponentModel;
using NetWatchr.Core.Games;
using NetWatchr.Platform;
using Spectre.Console.Cli;

namespace NetWatchr.Cli.Commands;

/// <summary><c>netwatchr-cli test &lt;folder&gt;</c>: a game's checks and all its tests. Exit code 0 only if every part ran and passed.</summary>
internal sealed class TestCommand : Command<TestCommand.Settings>
{
    public sealed class Settings : GameSettings
    {
        [CommandOption("--only <KIND>")]
        [Description("Only Unity's tests of one kind: edit or play.")]
        public string? Only { get; init; }

        [CommandOption("--filter <NAMES>")]
        [Description("Only the tests whose full names match, as the engine matches them. The .NET tests are left out.")]
        public string? Filter { get; init; }
    }

    public override int Execute(CommandContext context, Settings settings, CancellationToken cancellationToken)
    {
        if (settings.Only is not (null or "edit" or "play"))
            return ProjectCheckText.Fail("--only is edit or play.");
        if (settings.Load(out string? problem) is not { } game)
            return ProjectCheckText.Fail(settings.Folder + ": " + problem);
        TestPlan plan = new(settings.Only switch { "edit" => UnityTests.EditMode, "play" => UnityTests.PlayMode, _ => null }, settings.Filter, BuildServer.IsHere);
        GameTester tester = new(new UnityWorkspace(), TimeProvider.System, Cli.Log());
        using StopSignal stop = new(cancellationToken);
        TestsEnd end;
        try
        {
            end = CliLoop.Run(() => tester.TestAsync(game, plan, ProjectChecks.BeforeTests(game.Folder), new Lines(), stop.Token), () => { }, TimeSpan.FromSeconds(1));
        }
        catch (OperationCanceledException)
        {
            return ProjectCheckText.Fail("stopped before the last test.");
        }
        if (BuildServer.IsHere)
            BuildServer.Show(end.Logs, end.KeptLogs, BuildServer.Temporary, Console.Out);
        if (!end.Succeeded)
            return ProjectCheckText.Fail(end.Message);
        Console.Out.WriteLine(end.Message);
        return 0;
    }

    /// <summary>Plain lines: what a test said is never cut or wrapped.</summary>
    private sealed class Lines : IProgress<string>
    {
        public void Report(string value) => Console.Out.WriteLine(value);
    }
}

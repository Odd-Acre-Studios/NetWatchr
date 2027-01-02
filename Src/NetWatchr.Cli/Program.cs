using Spectre.Console.Cli;

namespace NetWatchr.Cli;

internal static class Program
{
    public static int Main(string[] args) => CliApp.Create().Run(args);
}

/// <summary>The command tree, built in one place so the tests run exactly what the exe runs.</summary>
internal static class CliApp
{
    public static CommandApp Create()
    {
        var app = new CommandApp();
        app.Configure(config =>
        {
            config.SetApplicationName("netwatchr-cli");
            config.AddCommand<Commands.VersionCommand>("version")
                .WithDescription("Print NetWatchr's version.");
            config.AddCommand<Commands.SessionsCommand>("sessions")
                .WithDescription("Show every game session on this machine: its processes, round trips, frame rates and flags.");
            config.AddCommand<Commands.GamesCommand>("games")
                .WithDescription("List the games (Unity, Unreal and Godot projects with a netwatchr.json) in folders.");
            config.AddCommand<Commands.BuildCommand>("build")
                .WithDescription("Build a game's Windows player (development by default), as the app does.");
            config.AddCommand<Commands.TestCommand>("test")
                .WithDescription("A game's checks, then its tests: plain .NET ones, then Unity's or Unreal's, without a window.");
            config.AddCommand<Commands.RunCommand>("run")
                .WithDescription("Run a server and clients of a game, watch them, then stop them cleanly.");
            config.AddCommand<Commands.PlayCommand>("play")
                .WithDescription("A single-player playtest: build, start the game, show its gameplay lines live, save the session.");
            config.AddCommand<Commands.DriveCommand>("drive")
                .WithDescription("Play a game by a list of steps, off screen and without sound, and put its pictures on one sheet.");
            config.AddBranch("kit", kit =>
            {
                kit.SetDescription("NetWatchr's kit inside a game: telemetry, a player's hands and pictures.");
                kit.AddCommand<Commands.KitInstallCommand>("install")
                    .WithDescription("Put the kit in a Unity game, or this NetWatchr's over an older one.");
                kit.AddCommand<Commands.KitCheckCommand>("check")
                    .WithDescription("Fail when a game's kit was changed or isn't this NetWatchr's (for CI).");
            });
            config.AddCommand<Commands.SpellingCommand>("spelling")
                .WithDescription("Fail when a project's text files have British spellings.");
            config.AddCommand<Commands.ArchitectureCommand>("architecture")
                .WithDescription("Fail when a game's assemblies or modules use what architecture/modules.json or their role doesn't allow.");
            config.AddCommand<Commands.BuildLimitsCommand>("build-limits")
                .WithDescription("Prove on this computer that a compiler gone wrong is stopped.");
            config.AddBranch("hand-over", hand =>
            {
                hand.SetDescription("A tested build, from one CI job to another, proven to be the same.");
                hand.AddCommand<Commands.HandOverGiveCommand>("give")
                    .WithDescription("Put a game's build in the folder the runners share, and its hash in the step's outputs.");
                hand.AddCommand<Commands.HandOverTakeCommand>("take")
                    .WithDescription("Take it from there, and fail unless every file is the one that was given.");
            });
            config.AddCommand<Commands.BumpCommand>("bump")
                .WithDescription("Raise a game's version, which asks for its release.");
            config.AddBranch("release", release =>
            {
                release.SetDescription("A game's release to itch.io, from CI.");
                release.AddCommand<Commands.ReleaseCheckCommand>("check")
                    .WithDescription("Whether the game's version still needs releasing, for the steps after it.");
                release.AddCommand<Commands.ReleasePublishCommand>("publish")
                    .WithDescription("Upload the build that CI tested, then tag its version. --dry-run sends nothing.");
                release.AddCommand<Commands.ReleaseSetupCommand>("setup")
                    .WithDescription("Once for each repository, by hand: the key and the page that CI releases with.");
            });
            config.AddCommand<Commands.CheckCommand>("check")
                .WithDescription("The network check: a headless server and bot clients, their logs and telemetry checked (what CI runs).");
            config.AddCommand<Commands.CommandCommand>("command")
                .WithDescription("Run a command from a running game process's own table (its F1 commands), or list them.");
        });
        return app;
    }
}

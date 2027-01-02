using System.ComponentModel;
using NetWatchr.Core.Games;
using NetWatchr.Core.Projects;
using NetWatchr.Platform;
using Spectre.Console;
using Spectre.Console.Cli;

namespace NetWatchr.Cli.Commands;

/// <summary><c>netwatchr-cli bump &lt;folder&gt; [--part minor] [--to 0.3.0]</c>: raises a game's version, which asks for a release.</summary>
internal sealed class BumpCommand : Command<BumpCommand.Settings>
{
    public sealed class Settings : GameSettings
    {
        [CommandOption("--part <PART>")]
        [Description("patch (0.1.0 to 0.1.1, unless told otherwise), minor (0.2.0) or major (1.0.0).")]
        public VersionPart? Part { get; init; }

        [CommandOption("--to <VERSION>")]
        [Description("This version instead, such as 0.3.0.")]
        public string? To { get; init; }

        public override ValidationResult Validate() => Part is not null && To is not null ? ValidationResult.Error("--part or --to, not both.") : ValidationResult.Success();
    }

    public override int Execute(CommandContext context, Settings settings, CancellationToken cancellationToken) =>
        settings.Load(out string? problem) is { } game ? ProjectCheckText.Show(ProjectVersions.Raise(game, settings.Part ?? VersionPart.Patch, settings.To))
            : ProjectCheckText.Fail(settings.Folder + ": " + problem);
}

/// <summary><c>netwatchr-cli hand-over give &lt;folder&gt; --for check|release</c>: a tested build, for another CI job.</summary>
internal sealed class HandOverGiveCommand : Command<HandOverGiveCommand.Settings>
{
    public sealed class Settings : GameSettings
    {
        [CommandOption("--for <WHAT>", isRequired: true)]
        [Description("check (the Linux builds, for the network check) or release (what ships).")]
        public HandoverFor For { get; init; }
    }

    public override int Execute(CommandContext context, Settings settings, CancellationToken cancellationToken)
    {
        if (settings.Load(out string? problem) is not { } game)
            return ProjectCheckText.Fail(settings.Folder + ": " + problem);
        (string? hash, IReadOnlyList<string> said) = Handovers.Here().Give(game, settings.For);
        if (hash is not null && Environment.GetEnvironmentVariable("GITHUB_OUTPUT") is { Length: > 0 } outputs)
            File.AppendAllText(outputs, Handover.OutputName + "=" + hash + "\n");
        return ProjectCheckText.Show(new CheckEnd(hash is not null, said));
    }
}

/// <summary><c>netwatchr-cli hand-over take &lt;folder&gt; --for check|release --hash &lt;build-hash&gt;</c>: that build, proven to be the same.</summary>
internal sealed class HandOverTakeCommand : Command<HandOverTakeCommand.Settings>
{
    public sealed class Settings : CommandSettings
    {
        [CommandArgument(0, "<FOLDER>")]
        [Description("Where to put the build: a new folder.")]
        public string Folder { get; init; } = "";

        [CommandOption("--for <WHAT>", isRequired: true)]
        [Description("check or release, as it was given.")]
        public HandoverFor For { get; init; }

        [CommandOption("--hash <HASH>", isRequired: true)]
        [Description("The build-hash that the giving step wrote to its outputs.")]
        public string Hash { get; init; } = "";
    }

    public override int Execute(CommandContext context, Settings settings, CancellationToken cancellationToken)
    {
        (bool ok, IReadOnlyList<string> said) = Handovers.Here().Take(settings.Folder, settings.For, settings.Hash);
        return ProjectCheckText.Show(new CheckEnd(ok, said));
    }
}

/// <summary><c>netwatchr-cli release check &lt;folder&gt;</c>: whether this run of CI releases the game.</summary>
internal sealed class ReleaseCheckCommand : Command<GameSettings>
{
    public override int Execute(CommandContext context, GameSettings settings, CancellationToken cancellationToken)
    {
        if (settings.Load(out string? problem) is not { } game)
            return ProjectCheckText.Fail(settings.Folder + ": " + problem);
        (string? version, bool? release, string why) = Releases.Here().Check(game);
        if (version is null || release is null)
            return ProjectCheckText.Fail(why);
        if (Environment.GetEnvironmentVariable("GITHUB_OUTPUT") is { Length: > 0 } outputs)
            File.AppendAllText(outputs, "version=" + version + "\nrelease=" + (release == true ? "true" : "false") + "\n");
        Console.Out.WriteLine(why);
        return 0;
    }
}

/// <summary><c>netwatchr-cli release publish &lt;folder&gt; --build &lt;folder&gt; [--dry-run]</c>: to itch.io, from CI only.</summary>
internal sealed class ReleasePublishCommand : Command<ReleasePublishCommand.Settings>
{
    public sealed class Settings : GameSettings
    {
        [CommandOption("--build <FOLDER>", isRequired: true)]
        [Description("The build, as hand-over take put it there.")]
        public string Build { get; init; } = "";

        [CommandOption("--dry-run")]
        [Description("Say what would go, and send nothing. Works on any computer.")]
        public bool DryRun { get; init; }
    }

    public override int Execute(CommandContext context, Settings settings, CancellationToken cancellationToken) =>
        settings.Load(out string? problem) is { } game ? ProjectCheckText.Show(Releases.Here().Publish(game, settings.Build, settings.DryRun, Console.Out.WriteLine))
            : ProjectCheckText.Fail(settings.Folder + ": " + problem);
}

/// <summary><c>netwatchr-cli release setup &lt;folder&gt; --itch &lt;user/game&gt;</c>: once for each repository, by hand.</summary>
internal sealed class ReleaseSetupCommand : Command<ReleaseSetupCommand.Settings>
{
    public sealed class Settings : GameSettings
    {
        [CommandOption("--itch <USER/GAME>", isRequired: true)]
        [Description("The game's page on itch.io, which must exist.")]
        public string Itch { get; init; } = "";
    }

    public override int Execute(CommandContext context, Settings settings, CancellationToken cancellationToken)
    {
        if (settings.Load(out string? problem) is null)
            return ProjectCheckText.Fail(settings.Folder + ": " + problem);
        return Console.IsInputRedirected ? ProjectCheckText.Fail("this asks for a key, so a person has to run it in a terminal.")
            : ProjectCheckText.Show(Releases.Here().Setup(settings.Folder, settings.Itch, () =>
                AnsiConsole.Prompt(new TextPrompt<string>("itch.io API key, from your account settings there, under API keys (not shown):").Secret(null).AllowEmpty())));
    }
}

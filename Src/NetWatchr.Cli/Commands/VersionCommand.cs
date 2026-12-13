using System.Reflection;
using Spectre.Console;
using Spectre.Console.Cli;

namespace NetWatchr.Cli.Commands;

/// <summary><c>netwatchr-cli version</c>: the version this build carries (Directory.Build.props).</summary>
internal sealed class VersionCommand : Command
{
    public static string Version { get; } =
        typeof(VersionCommand).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? "0.0.0";

    public override int Execute(CommandContext context, CancellationToken cancellationToken)
    {
        AnsiConsole.WriteLine("NetWatchr " + Version);
        return 0;
    }
}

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
        });
        return app;
    }
}

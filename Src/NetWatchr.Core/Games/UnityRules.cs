using System.Globalization;
using NetWatchr.Core.Driving;

namespace NetWatchr.Core.Games;

/// <summary>How a Unity player is started to be driven.</summary>
public static class UnityRules
{
    /// <summary>
    /// A real window, so that the game gets what a player's gets from Windows, on a desktop of its own that nobody sees.
    /// The kit keeps it silent and takes the steps, and only with <c>-netwatchrRun</c>.
    /// </summary>
    public static ProcessSpec Driven(GameProject game, DrivePlan plan, string runFolder)
    {
        string log = Path.Combine(runFolder, DriveRules.Player + ".log");
        List<string> arguments = ["-screen-fullscreen", "0", "-screen-width", Text(plan.Width), "-screen-height", Text(plan.Height), "-logFile", log,
            "-label", DriveRules.Player, "-session", runFolder, "-telemetryLogs", Path.Combine(runFolder, DriveRules.Player),
            "-telemetrySessions", DriveRules.SessionsFolder(runFolder), "-netwatchrRun", runFolder, "-saveFolder", DriveRules.SavesFolder(runFolder)];
        arguments.AddRange(plan.Extra.Select(each => DriveRules.Filled(each, runFolder)));
        string folder = plan.ReleaseFolder ?? game.BuildFolder;
        return new ProcessSpec(DriveRules.Player, Path.Combine(folder, Path.GetFileName(game.Executable)), folder, arguments, log, Windowed: true) { EndsWithNetWatchr = true, IsUnseen = true };
    }

    private static string Text(int number) => number.ToString(CultureInfo.InvariantCulture);
}

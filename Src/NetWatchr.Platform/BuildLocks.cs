using System.Globalization;
using System.Text;
using NetWatchr.Core.Games;

namespace NetWatchr.Platform;

/// <summary>
/// Whose turn it is with an engine's build tool (<see cref="BuildTurns"/>), by files that are held open: Windows closes them when a build ends,
/// however it ends. NetWatchr's own says who builds. The other is the one Unreal's <c>Build.bat</c> holds, whoever started it.
/// </summary>
internal static class BuildLocks
{
    public static BuildTurn Take(string tool, string who, string temporary, DateTimeOffset now)
    {
        string named = Named(Path.GetFullPath(tool));
        string ours = Path.Combine(temporary, "NetWatchr-" + named + ".lock");
        FileStream held;
        try
        {
            held = new FileStream(ours, FileMode.OpenOrCreate, FileAccess.Write, FileShare.Read);
        }
        catch (IOException)
        {
            return new BuildTurn(null, Holder(ours));
        }
        if (IsHeld(Path.Combine(temporary, named + ".lock")))
        {
            held.Dispose();
            return new BuildTurn(null, "a build that NetWatchr didn't start");
        }
        held.SetLength(0);
        held.Write(Encoding.UTF8.GetBytes(who + "'s build, which began at " + now.UtcDateTime.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture) + " UTC"));
        held.Flush();
        return new BuildTurn(held, "");
    }

    /// <summary>A path as Build.bat names its lock for it.</summary>
    private static string Named(string path) => path.Replace('\\', '-').Replace(":", "", StringComparison.Ordinal);

    private static bool IsHeld(string path)
    {
        try
        {
            using FileStream free = new(path, FileMode.Open, FileAccess.Write, FileShare.ReadWrite | FileShare.Delete);
            return false;
        }
        catch (FileNotFoundException)
        {
            return false;
        }
        catch (IOException)
        {
            return true;
        }
    }

    private static string Holder(string path)
    {
        try
        {
            using FileStream file = new(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            using StreamReader reader = new(file);
            string who = reader.ReadToEnd();
            return who.Length > 0 ? who : "another build";
        }
        catch (IOException)
        {
            return "another build";
        }
    }
}

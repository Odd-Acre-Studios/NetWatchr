using System.Text;

namespace NetWatchr.Core.Games;

/// <summary>
/// Finds NetWatchr's telemetry in compiled code whatever its maker called it: a game's own had its own name, so a look for one name let others through (2027-01-02).
/// Every telemetry reads the option that names the sessions folder, and a kit names itself.
/// </summary>
public static class TelemetryTrace
{
    /// <summary>The option without its dash and its value, which each engine writes its own way.</summary>
    public const string Option = "telemetrySessions";

    private static readonly string[] s_programs = [".dll", ".exe", ".so", ".x86_64"];

    /// <summary>Names are kept with one byte to a letter, and text in C# and in Unreal with two.</summary>
    private static readonly byte[][] s_traces = [.. new[] { Option, GameProject.KitAssembly, GameProject.UnrealKit }.SelectMany(each => new[] { Encoding.UTF8.GetBytes(each), Encoding.Unicode.GetBytes(each) })];

    public static bool In(ReadOnlySpan<byte> code)
    {
        foreach (byte[] trace in s_traces)
        {
            if (code.IndexOf(trace) >= 0)
                return true;
        }
        return false;
    }

    /// <summary>Whether a file holds a game's code: a program, a library (an Unreal program for Linux has no extension), or IL2CPP's list of names and text.</summary>
    public static bool IsCode(string file)
    {
        string name = file[(file.LastIndexOfAny(['/', '\\']) + 1)..];
        return s_programs.Any(each => name.EndsWith(each, StringComparison.OrdinalIgnoreCase)) || name == "global-metadata.dat"
            || (!name.Contains('.', StringComparison.Ordinal) && file.Replace('\\', '/').Contains("/Binaries/Linux/", StringComparison.Ordinal));
    }

    /// <summary>The first of these files with telemetry in it, or null.</summary>
    public static string? Find(IEnumerable<string> files, Func<string, byte[]?> read) => files.Where(IsCode).FirstOrDefault(each => In(read(each)));
}

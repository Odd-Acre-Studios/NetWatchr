using System.Diagnostics;
using System.Globalization;
using System.Runtime.Versioning;
using System.Text;
using NetWatchr.Core.Games;

namespace NetWatchr.Platform;

/// <summary>One thing that was tried, and whether it went as it must.</summary>
public sealed record LimitProof(string What, bool Holds);

/// <summary>
/// Proves on this computer that a compiler gone wrong is stopped (<see cref="CompileLimits"/>): real programs are run through the same code
/// as an Unreal build and made to go wrong. It works in a temporary folder and needs no game.
/// </summary>
public static class BuildLimitsCheck
{
    private const long Gigabyte = 1024L * 1024 * 1024;

    /// <summary>Code that doubles until it can't be held.</summary>
    private const string Runaway =
        "template<int N, class... T> struct Twice : Twice<N - 1, T..., T...> {}; template<class... T> struct Twice<0, T...> {}; Twice<30, int, char> Big;";

    [SupportedOSPlatform("windows")]
    public static async Task RunAsync(Action<LimitProof> report, CancellationToken cancellationToken)
    {
        string folder = Path.Combine(Path.GetTempPath(), "netwatchr-limits-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        try
        {
            await ProveMemoryAsync(report, cancellationToken).ConfigureAwait(false);
            await ProveCompilerAsync(folder, report, cancellationToken).ConfigureAwait(false);
            await ProveTimeAsync(folder, report, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    [SupportedOSPlatform("windows")]
    private static async Task ProveMemoryAsync(Action<LimitProof> report, CancellationToken cancellationToken)
    {
        // Windows' own PowerShell: the Store's starts itself outside the job, which no compiler does. It commits memory without writing to it,
        // so the machine never holds it.
        string shell = Path.Combine(Environment.SystemDirectory, "WindowsPowerShell", "v1.0", "powershell.exe");
        string greedy = Convert.ToBase64String(Encoding.Unicode.GetBytes(
            "try { foreach ($i in 1..96) { $null = [Runtime.InteropServices.Marshal]::AllocHGlobal([IntPtr]256MB) } } catch { exit 3 }; exit 7"));
        CompileEnd end = await CompileLimits.Ours.RunAsync(
            _ => new UnityWorkspace().CompileAsync(shell, ["-NoProfile", "-EncodedCommand", greedy], CompileLimits.Ours, null, cancellationToken), () => "").ConfigureAwait(false);
        long limit = CompileLimits.Ours.ProcessMemory;
        report(new LimitProof(Text($"a program that wants 24 GB is refused at {limit / Gigabyte} (it got {Size(end.Run)} GB)"),
            end.Run.ExitCode == 3 && end.Run.LargestProcess > limit - Gigabyte && end.Run.LargestProcess <= limit));
        report(new LimitProof("it is tried once more, and not again", end.Runs == CompileLimits.MostRuns));
    }

    [SupportedOSPlatform("windows")]
    private static async Task ProveCompilerAsync(string folder, Action<LimitProof> report, CancellationToken cancellationToken)
    {
        if (FindCompiler() is not { } compiler)
        {
            report(new LimitProof("there is no C++ compiler here to prove it with (Visual Studio's C++ tools)", false));
            return;
        }
        // A small cap, to be quick.
        CompileLimits small = new(Gigabyte / 2, TimeSpan.FromMinutes(1));
        CompileEnd end = await CompileAsync("runaway", Runaway).ConfigureAwait(false);
        report(new LimitProof(Text($"cl.exe that runs away is stopped at its cap (it got {Size(end.Run)} GB of 0.5)"),
            end.Run.ExitCode != 0 && !end.Run.TimedOut && end.Broke is not null && end.Run.LargestProcess <= small.ProcessMemory));
        report(new LimitProof("it is tried once more, and not again", end.Runs == CompileLimits.MostRuns));
        end = await CompileAsync("wrong", "int x = \"no\";").ConfigureAwait(false);
        report(new LimitProof("a mistake in the code is not tried again", end.Run.ExitCode != 0 && end.Broke is null && end.Runs == 1));

        Task<CompileEnd> CompileAsync(string name, string code)
        {
            string log = Path.Combine(folder, name + ".log"), batch = Path.Combine(folder, name + ".bat");
            File.WriteAllText(Path.Combine(folder, name + ".cpp"), code);
            File.WriteAllText(batch, "@cd /d \"%~dp0\"\r\n@\"" + compiler + "\" /nologo /c " + name + ".cpp > " + name + ".log 2>&1\r\n");
            return small.RunAsync(_ => LimitedProcess.RunAsync(batch, [], small.ProcessMemory, small.Time, cancellationToken), () => File.ReadAllText(log));
        }
    }

    [SupportedOSPlatform("windows")]
    private static async Task ProveTimeAsync(string folder, Action<LimitProof> report, CancellationToken cancellationToken)
    {
        // A copy with a name of its own, so that no other ping counts.
        string name = "netwatchr-ping-" + Guid.NewGuid().ToString("N");
        string hangs = Path.Combine(folder, name + ".exe");
        File.Copy(Path.Combine(Environment.SystemDirectory, "PING.EXE"), hangs);
        CompileLimits brief = new(Gigabyte, TimeSpan.FromSeconds(3));
        Stopwatch watch = Stopwatch.StartNew();
        CompileEnd end = await brief.RunAsync(_ => LimitedProcess.RunAsync(hangs, ["-n", "97", "127.0.0.1"], brief.ProcessMemory, brief.Time, cancellationToken), () => "").ConfigureAwait(false);
        report(new LimitProof(Text($"a build that hangs is stopped after its time, twice ({watch.Elapsed.TotalSeconds:0} s)"),
            end.Run.TimedOut && end.Runs == CompileLimits.MostRuns && watch.Elapsed < TimeSpan.FromSeconds(20)));
        await Task.Delay(500, cancellationToken).ConfigureAwait(false);
        Process[] left = Process.GetProcessesByName(name);
        report(new LimitProof("nothing it started is left", left.Length == 0));
        foreach (Process each in left)
        {
            each.Kill();
            await each.WaitForExitAsync(cancellationToken).ConfigureAwait(false);
            each.Dispose();
        }
    }

    /// <summary>Visual Studio's newest C++ compiler, through the finder Visual Studio installs for this.</summary>
    private static string? FindCompiler()
    {
        string finder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), "Microsoft Visual Studio", "Installer", "vswhere.exe");
        if (!File.Exists(finder))
            return null;
        ProcessStartInfo start = new(finder) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true };
        foreach (string argument in new[] { "-latest", "-products", "*", "-requires", "Microsoft.VisualStudio.Component.VC.Tools.x86.x64", "-property", "installationPath" })
            start.ArgumentList.Add(argument);
        using Process process = Process.Start(start)!;
        string tools = Path.Combine(process.StandardOutput.ReadToEnd().Trim(), "VC", "Tools", "MSVC");
        process.WaitForExit();
        return !Path.IsPathRooted(tools) || !Directory.Exists(tools) ? null
            : Directory.EnumerateDirectories(tools).OrderByDescending(each => Version.TryParse(Path.GetFileName(each), out Version? version) ? version : new Version())
                .Select(each => Path.Combine(each, "bin", "Hostx64", "x64", "cl.exe")).FirstOrDefault(File.Exists);
    }

    private static string Size(CompileRun run) => Text($"{run.LargestProcess / (double)Gigabyte:0.00}");

    private static string Text(FormattableString text) => text.ToString(CultureInfo.InvariantCulture);
}

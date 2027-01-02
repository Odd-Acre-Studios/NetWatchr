using System.ComponentModel;
using System.Diagnostics;
using System.Text;

namespace NetWatchr.Platform;

/// <summary>Runs the small programs that a release needs (git, gh, butler) without a window.</summary>
internal static class Programs
{
    /// <param name="input">What it reads, such as a secret: a command line can be read by every other program.</param>
    /// <param name="shown">Its output goes straight to ours instead of being returned.</param>
    /// <returns>Its exit code, what it printed and what it complained about. Without the program: -1, and a sentence that says so.</returns>
    public static (int ExitCode, string Output, string Error) Run(string program, IReadOnlyList<string> arguments, string? folder = null, string? input = null, bool shown = false)
    {
        ProcessStartInfo start = new(program)
        {
            UseShellExecute = false,
            CreateNoWindow = !shown,
            RedirectStandardOutput = !shown,
            RedirectStandardError = !shown,
            RedirectStandardInput = true,
            WorkingDirectory = folder ?? "",
        };
        if (!shown)
            start.StandardOutputEncoding = Encoding.UTF8;
        foreach (string argument in arguments)
            start.ArgumentList.Add(argument);
        // They say what is wrong instead of asking for a name and a password.
        start.Environment["GIT_TERMINAL_PROMPT"] = "0";
        start.Environment["GH_PROMPT_DISABLED"] = "1";
        try
        {
            using Process run = Process.Start(start)!;
            Task<string> output = shown ? Task.FromResult("") : run.StandardOutput.ReadToEndAsync(), error = shown ? Task.FromResult("") : run.StandardError.ReadToEndAsync();
            if (input is not null)
                run.StandardInput.Write(input);
            run.StandardInput.Close();
            run.WaitForExit();
            return (run.ExitCode, output.GetAwaiter().GetResult().Trim(), error.GetAwaiter().GetResult().Trim());
        }
        catch (Win32Exception)
        {
            return (-1, "", program + " isn't installed here.");
        }
    }
}

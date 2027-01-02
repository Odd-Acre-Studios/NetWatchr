using System.Collections;
using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32.SafeHandles;
using NetWatchr.Core.Games;

namespace NetWatchr.Platform;

/// <summary>
/// Runs a batch file or program and all it starts in one Windows job: each process may commit only so much memory, and,
/// unless told otherwise, none outlives the run, or NetWatchr. It gets no window, and what it prints is dropped: a compile writes its own log.
/// </summary>
internal static partial class LimitedProcess
{
    private const int ExtendedLimits = 9;
    private const int ProcessorRate = 15;
    private const uint RateIsHardCap = 0x1 | 0x4;
    private const uint LimitProcessMemory = 0x100;
    private const uint KillOnClose = 0x2000;
    private const uint LeavesChildrenOut = 0x1000;
    private const uint Suspended = 0x4;
    private const uint UnicodeEnvironment = 0x400;
    private const uint NoWindow = 0x08000000;
    private const uint AllAccess = 0x10000000;

    public static async Task<CompileRun> RunAsync(string file, IReadOnlyList<string> arguments, long processMemory, TimeSpan time, CancellationToken cancellationToken,
        bool endsAll = true, IReadOnlyDictionary<string, string>? environment = null, int? cores = null)
    {
        cancellationToken.ThrowIfCancellationRequested();
        using SafeFileHandle job = CreateJobObject(0, 0);
        Must(!job.IsInvalid);
        var limits = new Extended { Flags = LimitProcessMemory | (endsAll ? KillOnClose : 0), ProcessMemory = (nuint)processMemory };
        Must(SetInformationJobObject(job, ExtendedLimits, ref limits, Marshal.SizeOf<Extended>()));
        if (cores is { } most && most < Environment.ProcessorCount)
        {
            // A share of all cores, not certain ones: two builds told to use four would otherwise get the same four. In hundredths of a percent.
            Rate rate = new() { Flags = RateIsHardCap, Share = (uint)Math.Max(1, most * 10000 / Environment.ProcessorCount) };
            Must(SetInformationJobObject(job, ProcessorRate, ref rate, Marshal.SizeOf<Rate>()));
        }


        // Suspended until it is in the job, so that nothing it starts can slip out.
        Made made = Create(CommandLine(file, arguments), EnvironmentBlock(endsAll, environment), null, null, Suspended | UnicodeEnvironment | NoWindow);
        using var handle = new SafeProcessHandle(made.Process, ownsHandle: true);
        using var thread = new SafeFileHandle(made.Thread, ownsHandle: true);
        Process process;
        try
        {
            Must(AssignProcessToJobObject(job, handle));
            process = Process.GetProcessById(made.ProcessId);
            Must(ResumeThread(thread) != uint.MaxValue);
        }
        catch
        {
            TerminateProcess(handle, 1);
            throw;
        }

        using (process)
        using (var limit = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken))
        {
            limit.CancelAfter(time);
            bool timedOut = false;
            try
            {
                await process.WaitForExitAsync(limit.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                if (endsAll)
                    Must(TerminateJobObject(job, 1));
                else
                    process.Kill(entireProcessTree: true);
                await process.WaitForExitAsync(CancellationToken.None).ConfigureAwait(false);
                cancellationToken.ThrowIfCancellationRequested();
                timedOut = true;
            }
            Must(QueryInformationJobObject(job, ExtendedLimits, out Extended used, Marshal.SizeOf<Extended>(), 0));
            Must(GetExitCodeProcess(handle, out int exitCode));
            return new CompileRun(timedOut ? 1 : exitCode, timedOut, (long)used.PeakProcess);
        }
    }

    /// <summary>
    /// Ends this process when what is returned is closed, which Windows does when NetWatchr is gone, killed or not. What it starts
    /// itself is left out: an engine's helpers serve other projects too, and a game's hidden server saves and quits by itself.
    /// </summary>
    public static SafeFileHandle EndWithNetWatchr(Process process)
    {
        SafeFileHandle job = CreateJobObject(0, 0);
        Must(!job.IsInvalid);
        Extended limits = new() { Flags = KillOnClose | LeavesChildrenOut };
        Must(SetInformationJobObject(job, ExtendedLimits, ref limits, Marshal.SizeOf<Extended>()));
        using SafeProcessHandle handle = new(process.Handle, ownsHandle: false);
        Must(AssignProcessToJobObject(job, handle));
        return job;
    }

    /// <summary>
    /// Starts a game with a real window on a Windows desktop of its own. Windows sends the mouse and keyboard only to the desktop that
    /// is shown, and this one never is. What is returned with it ends the game when it is closed, or when NetWatchr is gone.
    /// </summary>
    public static (Process Game, IDisposable Holds) StartUnseen(ProcessSpec spec)
    {
        string name = "NetWatchr-" + Guid.NewGuid().ToString("N");
        nint desktop = CreateDesktop(name, 0, 0, 0, AllAccess, 0);
        Must(desktop != 0);
        Unseen holds = new(desktop);
        try
        {
            string line = string.Join(' ', spec.Arguments.Prepend(spec.Executable).Select(Quoted));
            Made made = Create(line, EnvironmentBlock(withoutHelpers: false), name, spec.WorkingFolder, Suspended | UnicodeEnvironment);
            using SafeProcessHandle handle = new(made.Process, ownsHandle: true);
            using SafeFileHandle thread = new(made.Thread, ownsHandle: true);
            try
            {
                Process process = Process.GetProcessById(made.ProcessId);
                holds.Job = EndWithNetWatchr(process);
                Must(ResumeThread(thread) != uint.MaxValue);
                return (process, holds);
            }
            catch
            {
                TerminateProcess(handle, 1);
                throw;
            }
        }
        catch
        {
            holds.Dispose();
            throw;
        }
    }

    /// <summary>One argument as Windows programs read it: quotes and the backslashes before them are escaped.</summary>
    internal static string Quoted(string argument)
    {
        if (argument.Length > 0 && argument.AsSpan().IndexOfAny(" \t\"") < 0)
            return argument;
        StringBuilder quoted = new("\"");
        int slashes = 0;
        foreach (char each in argument)
        {
            if (each == '\\')
            {
                slashes++;
                continue;
            }
            quoted.Append('\\', each == '"' ? slashes * 2 + 1 : slashes).Append(each);
            slashes = 0;
        }
        return quoted.Append('\\', slashes * 2).Append('"').ToString();
    }

    private sealed class Unseen(nint desktop) : IDisposable
    {
        public SafeFileHandle? Job { get; set; }

        public void Dispose()
        {
            Job?.Dispose();
            CloseDesktop(desktop);
        }
    }

    /// <summary>Through cmd, which runs batch files and programs alike, with whatever holds more than plain characters quoted.</summary>
    internal static string CommandLine(string file, IReadOnlyList<string> arguments)
    {
        string shell = Environment.GetEnvironmentVariable("ComSpec") ?? Path.Combine(Environment.SystemDirectory, "cmd.exe");
        IEnumerable<string> words = arguments.Prepend(file).Select(word => word.AsSpan().IndexOfAny(" \t=&()^;,|<>") >= 0 ? "\"" + word + "\"" : word);
        return "\"" + shell + "\" /d /s /c \"" + string.Join(' ', words) + "\"";
    }

    /// <summary>
    /// This process's environment and, when all of it ends together, no build helpers that stay behind for the next build: they would end with this
    /// job while another project's build may be using them.
    /// </summary>
    private static string EnvironmentBlock(bool withoutHelpers, IReadOnlyDictionary<string, string>? more = null)
    {
        var all = new SortedDictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (DictionaryEntry each in Environment.GetEnvironmentVariables())
            all[(string)each.Key] = (string?)each.Value ?? "";
        if (withoutHelpers)
        {
            all["MSBUILDDISABLENODEREUSE"] = "1";
            all["UseSharedCompilation"] = "false";
        }
        foreach ((string name, string value) in more ?? new Dictionary<string, string>())
            all[name] = value;
        var block = new StringBuilder();
        foreach ((string name, string value) in all)
            block.Append(name).Append('=').Append(value).Append('\0');
        return block.Append('\0').ToString();
    }

    private static unsafe Made Create(string commandLine, string environment, string? desktop, string? folder, uint flags)
    {
        var startup = new Startup { Size = Marshal.SizeOf<Startup>() };
        // Windows writes into the command line it's given.
        char[] line = [.. commandLine, '\0'];
        fixed (char* writable = line)
        fixed (char* block = environment)
        fixed (char* where = desktop)
        fixed (char* working = folder)
        {
            startup.Desktop = (nint)where;
            Must(CreateProcess(0, writable, 0, 0, false, flags, block, (nint)working, ref startup, out Made made));
            return made;
        }
    }

    private static void Must(bool worked)
    {
        if (!worked)
            throw new Win32Exception(Marshal.GetLastPInvokeError());
    }

    /// <summary>JOBOBJECT_EXTENDED_LIMIT_INFORMATION.</summary>
    [StructLayout(LayoutKind.Sequential)]
    private struct Extended
    {
        public long ProcessTime;
        public long JobTime;
        public uint Flags;
        public nuint SmallestSet;
        public nuint LargestSet;
        public uint Processes;
        public nuint Affinity;
        public uint Priority;
        public uint Scheduling;
        public ulong Reads;
        public ulong Writes;
        public ulong Others;
        public ulong Read;
        public ulong Written;
        public ulong Other;
        public nuint ProcessMemory;
        public nuint JobMemory;
        public nuint PeakProcess;
        public nuint PeakJob;
    }

    /// <summary>JOBOBJECT_CPU_RATE_CONTROL_INFORMATION.</summary>
    [StructLayout(LayoutKind.Sequential)]
    private struct Rate
    {
        public uint Flags;
        public uint Share;
    }

    /// <summary>STARTUPINFOW.</summary>
    [StructLayout(LayoutKind.Sequential)]
    private struct Startup
    {
        public int Size;
        public nint Reserved;
        public nint Desktop;
        public nint Title;
        public int X;
        public int Y;
        public int Width;
        public int Height;
        public int CharactersAcross;
        public int CharactersDown;
        public int Fill;
        public uint Flags;
        public short Show;
        public short ReservedSize;
        public nint ReservedBytes;
        public nint Input;
        public nint Output;
        public nint Error;
    }

    /// <summary>PROCESS_INFORMATION.</summary>
    [StructLayout(LayoutKind.Sequential)]
    private struct Made
    {
        public nint Process;
        public nint Thread;
        public int ProcessId;
        public int ThreadId;
    }

    [LibraryImport("user32.dll", EntryPoint = "CreateDesktopW", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
    private static partial nint CreateDesktop(string name, nint device, nint mode, uint flags, uint access, nint security);

    [LibraryImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool CloseDesktop(nint desktop);

    [LibraryImport("kernel32.dll", EntryPoint = "CreateJobObjectW", SetLastError = true)]
    private static partial SafeFileHandle CreateJobObject(nint security, nint name);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool SetInformationJobObject(SafeFileHandle job, int kind, ref Extended information, int size);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool SetInformationJobObject(SafeFileHandle job, int kind, ref Rate information, int size);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool QueryInformationJobObject(SafeFileHandle job, int kind, out Extended information, int size, nint used);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool AssignProcessToJobObject(SafeFileHandle job, SafeProcessHandle process);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool TerminateJobObject(SafeFileHandle job, uint exitCode);

    [LibraryImport("kernel32.dll", EntryPoint = "CreateProcessW", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static unsafe partial bool CreateProcess(nint application, char* commandLine, nint processSecurity, nint threadSecurity, [MarshalAs(UnmanagedType.Bool)] bool inherit,
        uint flags, char* environment, nint folder, ref Startup startup, out Made made);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    private static partial uint ResumeThread(SafeFileHandle thread);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool TerminateProcess(SafeProcessHandle process, uint exitCode);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetExitCodeProcess(SafeProcessHandle process, out int exitCode);
}

using System.Diagnostics.CodeAnalysis;

namespace NetWatchr.Core.Sessions;

/// <summary>The machine-wide folder game processes register in (a real folder in the app, a fake in tests).</summary>
public interface ISessionDirectory
{
    /// <summary>Every registration whose process is still running.</summary>
    IReadOnlyList<SessionRegistration> Scan();

    /// <summary>
    /// Whether this very registration is still there: a process that stopped normally removed it. A file with the same number may be another game's,
    /// left when that one was killed.
    /// </summary>
    bool IsRegistered(SessionRegistration registration);

    bool IsAlive(int processId);
}

/// <summary>Opens a game process's telemetry socket on the loopback address.</summary>
public interface ITelemetryConnector
{
    /// <summary>The connection, or null if nothing answered on that port.</summary>
    ITelemetryConnection? Connect(int port);
}

/// <summary>
/// One open telemetry socket. Lines arrive on the connection's own thread and wait here until the monitor's thread
/// takes them, so the model is only ever touched by one thread.
/// </summary>
public interface ITelemetryConnection : IDisposable
{
    bool IsOpen { get; }

    bool TryRead([NotNullWhen(true)] out string? line);

    /// <summary>Sends one line; false if the connection has closed.</summary>
    bool Send(string line);
}

/// <summary>Where sessions are recorded, and how old ones are pruned.</summary>
public interface IRecordingStore
{
    IRecording Begin(string product, DateTimeOffset startedUtc);

    /// <summary>Deletes recordings past the retention limits, never <paramref name="keep"/> or a pinned one; returns how many.</summary>
    int Prune(string? keep);
}

/// <summary>One session being recorded: a folder per process, a file per kind.</summary>
public interface IRecording : IDisposable
{
    string Folder { get; }

    void Write(string process, string file, string line);

    /// <summary>Writes the session's summary and closes every file.</summary>
    void Finish(string summaryJson);
}

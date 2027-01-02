using System.Collections.Concurrent;
using System.IO.Pipes;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using NetWatchr.Core.Driving;

namespace NetWatchr.Platform;

/// <summary>
/// Where the command that keeps a game up hears from the ones that come after it: a pipe only this user can open, named for the game's
/// folder. It is gone when that command is, so a game that is no longer there is never taken for one that is.
/// </summary>
public sealed class DriveDesk : IDriveOrders, IDisposable
{
    private static readonly TimeSpan StartWait = TimeSpan.FromSeconds(10);

    private readonly NamedPipeServerStream _pipe;
    private readonly ConcurrentQueue<DriveOrder> _waiting = new();
    private readonly CancellationTokenSource _closing = new();
    private readonly Task _listening;

    private DriveDesk(NamedPipeServerStream pipe)
    {
        _pipe = pipe;
        _listening = Task.Run(ListenAsync);
    }

    /// <summary>Opens the desk, or returns null when a game is already up under this name.</summary>
    public static DriveDesk? Open(string gameFolder, string name)
    {
        try
        {
            return new DriveDesk(new NamedPipeServerStream(PipeName(gameFolder, name), PipeDirection.InOut, 1, PipeTransmissionMode.Byte,
                PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly | PipeOptions.FirstPipeInstance));
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    public DriveOrder? Next() => _waiting.TryDequeue(out DriveOrder? order) ? order : null;

    /// <summary>The same for every way to write the folder.</summary>
    internal static string PipeName(string gameFolder, string name)
    {
        string folder = Path.TrimEndingDirectorySeparator(Path.GetFullPath(gameFolder)).ToUpperInvariant();
        return "NetWatchr.Drive." + Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(folder + "|" + name)))[..16];
    }

    private async Task ListenAsync()
    {
        while (!_closing.IsCancellationRequested)
        {
            try
            {
                await _pipe.WaitForConnectionAsync(_closing.Token).ConfigureAwait(false);
                await ServeAsync().ConfigureAwait(false);
            }
            catch (Exception exception) when (exception is IOException or OperationCanceledException or JsonException)
            {
                // Whoever asked has gone, or the desk closes.
            }
            try
            {
                if (_pipe.IsConnected && OperatingSystem.IsWindows())
                    _pipe.WaitForPipeDrain();
                _pipe.Disconnect();
            }
            catch (Exception exception) when (exception is IOException or InvalidOperationException or ObjectDisposedException)
            {
                // It had gone already.
            }
        }
    }

    private async Task ServeAsync()
    {
        using StreamReader reader = new(_pipe, Encoding.UTF8, false, 1024, leaveOpen: true);
        if (await reader.ReadLineAsync(_closing.Token).ConfigureAwait(false) is not { } line || JsonSerializer.Deserialize<Asked>(line) is not { } asked)
            return;
        IReadOnlyList<DriveStep> steps;
        try
        {
            steps = asked.Steps is null ? [] : DriveScript.Parse(asked.Steps);
        }
        catch (DriveScriptException wrong)
        {
            Answer(new Said(null, new DriveResult(wrong.Message, [], null, [])));
            return;
        }
        using CancellationTokenSource left = CancellationTokenSource.CreateLinkedTokenSource(_closing.Token);
        TaskCompletionSource<DriveResult> done = new(TaskCreationOptions.RunContinuationsAsynchronously);
        _waiting.Enqueue(new DriveOrder(steps, TimeSpan.FromSeconds(asked.Most), new Teller(this), left.Token, result => done.TrySetResult(result)));
        // Nothing more comes, so this ends when whoever asked goes.
        Task<string?> gone = reader.ReadLineAsync(left.Token).AsTask();
        await Task.WhenAny(done.Task, gone).ConfigureAwait(false);
        if (!done.Task.IsCompleted)
            await left.CancelAsync().ConfigureAwait(false);
        Answer(new Said(null, await done.Task.WaitAsync(_closing.Token).ConfigureAwait(false)));
        await left.CancelAsync().ConfigureAwait(false);
        try
        {
            await gone.ConfigureAwait(false);
        }
        catch (Exception exception) when (exception is IOException or OperationCanceledException)
        {
            // As it should.
        }
    }

    private void Answer(Said said)
    {
        try
        {
            _pipe.Write(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(said) + "\n"));
        }
        catch (Exception exception) when (exception is IOException or InvalidOperationException)
        {
            // Whoever asked has gone.
        }
    }

    public void Dispose()
    {
        _closing.Cancel();
        try
        {
            _listening.Wait(TimeSpan.FromSeconds(2));
        }
        catch (AggregateException)
        {
            // It is closing anyway.
        }
        _pipe.Dispose();
        _closing.Dispose();
    }

    /// <summary>Hands steps to the command that keeps the game up, and waits until they are done. Null when there is no game up.</summary>
    /// <param name="steps">The steps, or null to ask the game to quit.</param>
    public static async Task<DriveResult?> AskAsync(string gameFolder, string name, string? steps, TimeSpan most, IProgress<string>? said, CancellationToken cancellationToken,
        TimeSpan? startWait = null)
    {
        string pipeName = PipeName(gameFolder, name);
        // The command that keeps it up may only just have been started.
        for (DateTime until = DateTime.UtcNow + (steps is null ? TimeSpan.Zero : startWait ?? StartWait); !IsOpen(pipeName);)
        {
            if (DateTime.UtcNow >= until)
                return null;
            await Task.Delay(100, cancellationToken).ConfigureAwait(false);
        }
        using NamedPipeClientStream pipe = new(".", pipeName, PipeDirection.InOut, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
        try
        {
            // It takes one at a time, and none while the game starts.
            await pipe.ConnectAsync(DriveSession.StartWait + most, cancellationToken).ConfigureAwait(false);
            await pipe.WriteAsync(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(new Asked(steps, most.TotalSeconds)) + "\n"), cancellationToken).ConfigureAwait(false);
            using StreamReader reader = new(pipe, Encoding.UTF8);
            while (await reader.ReadLineAsync(cancellationToken).ConfigureAwait(false) is { } line)
            {
                Said told = JsonSerializer.Deserialize<Said>(line)!;
                if (told.Done is { } result)
                    return result;
                said?.Report(told.Line ?? "");
            }
        }
        catch (TimeoutException)
        {
            return Failed("The game that is up was busy with something else all the time.");
        }
        catch (IOException)
        {
            // The same as an end without an answer.
        }
        return Failed("The command that kept the game up ended before it answered.");
    }

    private static DriveResult Failed(string why) => new(why, [], null, []);

    /// <summary>Looking in the list, since opening a pipe to see whether it is there would take its turn.</summary>
    private static bool IsOpen(string pipeName) => Directory.EnumerateFiles(@"\\.\pipe\").Any(each => each.EndsWith("\\" + pipeName, StringComparison.Ordinal));

    private sealed record Asked(string? Steps, double Most);

    private sealed record Said(string? Line, DriveResult? Done);

    private sealed class Teller(DriveDesk desk) : IProgress<string>
    {
        public void Report(string value) => desk.Answer(new Said(value, null));
    }
}

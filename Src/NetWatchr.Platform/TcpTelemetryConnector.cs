using System.Collections.Concurrent;
using System.Diagnostics.CodeAnalysis;
using System.Net;
using System.Net.Sockets;
using System.Text;
using NetWatchr.Core.Sessions;

namespace NetWatchr.Platform;

/// <summary>Connects to game processes' telemetry on the loopback address only.</summary>
public sealed class TcpTelemetryConnector : ITelemetryConnector
{
    public static readonly TimeSpan ConnectTimeout = TimeSpan.FromSeconds(1);

    public ITelemetryConnection? Connect(int port)
    {
        var client = new TcpClient();
        try
        {
            Task connect = client.ConnectAsync(IPAddress.Loopback, port);
            if (!connect.Wait(ConnectTimeout))
            {
                // Closing the client aborts the attempt, which then fails; its failure is read here, so it isn't
                // reported later as an unobserved task exception (dozens of "Crash: background task" lines in the log).
                _ = connect.ContinueWith(attempt => attempt.Exception, TaskContinuationOptions.OnlyOnFaulted);
                client.Dispose();
                return null;
            }
            return new TcpTelemetryConnection(client);
        }
        catch (AggregateException exception) when (exception.InnerException is SocketException)
        {
            client.Dispose();
            return null;
        }
        catch (SocketException)
        {
            client.Dispose();
            return null;
        }
    }
}

/// <summary>
/// One game process's telemetry socket. A reader thread queues each line; the monitor's thread takes them with
/// <see cref="TryRead"/>. Lines past <see cref="MostQueued"/> are dropped (the monitor has stalled) rather than
/// growing without bound.
/// </summary>
internal sealed class TcpTelemetryConnection : ITelemetryConnection
{
    public const int MostQueued = 20_000;

    private readonly TcpClient _client;
    private readonly NetworkStream _stream;
    private readonly ConcurrentQueue<string> _lines = new();
    private readonly Lock _sendGate = new();
    private volatile bool _open = true;

    public TcpTelemetryConnection(TcpClient client)
    {
        _client = client;
        _stream = client.GetStream();
        var reader = new Thread(Read) { IsBackground = true, Name = "Telemetry read" };
        reader.Start();
    }

    /// <summary>Open until the game closes it; lines already received can still be read after.</summary>
    public bool IsOpen => _open || !_lines.IsEmpty;

    public long Dropped { get; private set; }

    public bool TryRead([NotNullWhen(true)] out string? line) => _lines.TryDequeue(out line);

    public bool Send(string line)
    {
        if (!_open)
            return false;
        byte[] bytes = Encoding.UTF8.GetBytes(line + "\n");
        lock (_sendGate)
        {
            try
            {
                _stream.Write(bytes);
                return true;
            }
            catch (Exception exception) when (exception is IOException or ObjectDisposedException)
            {
                _open = false;
                return false;
            }
        }
    }

    private void Read()
    {
        try
        {
            using var reader = new StreamReader(_stream, new UTF8Encoding(false));
            while (reader.ReadLine() is { } line)
            {
                if (_lines.Count < MostQueued)
                    _lines.Enqueue(line);
                else
                    Dropped++;
            }
        }
        catch (Exception exception) when (exception is IOException or ObjectDisposedException)
        {
            // The game stopped, or the monitor closed the connection.
        }
        _open = false;
    }

    public void Dispose()
    {
        _open = false;
        _client.Dispose();
    }
}

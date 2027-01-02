using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;

namespace OddAcre.NetWatchr
{
    /// <summary>
    /// The socket NetWatchr connects to: TCP on the loopback address only (nothing off this machine can reach it),
    /// on a port the system picks, one JSON object per line each way. Every watcher gets the hello first, then every
    /// line broadcast after it joined. What watchers send is queued for the main thread (<see cref="Incoming"/>).
    /// </summary>
    /// <remarks>
    /// Never blocks the game: each watcher has its own writer thread and a bounded queue, and a watcher too slow to
    /// keep up loses lines (counted in <see cref="Dropped"/>) rather than holding up a frame.
    /// </remarks>
    internal sealed class TelemetryServer : IDisposable
    {
        public const int MostWatchers = 8;
        public const int MostQueuedLines = 2000;
        public const int MostUnheard = 500;
        public const int LongestLine = 8192;

        private readonly TcpListener _listener;
        private readonly Func<string> _hello;
        private readonly List<Watcher> _watchers = new List<Watcher>();
        private readonly List<string> _unheard = new List<string>();
        private readonly object _gate = new object();
        private readonly Thread _acceptor;
        private int _nextId;
        private long _dropped;
        private volatile bool _stopping;

        public TelemetryServer(Func<string> hello, int port = 0, bool anyInterface = false)
        {
            _hello = hello;
            _listener = new TcpListener(anyInterface ? IPAddress.Any : IPAddress.Loopback, port);
            _listener.Start();
            Port = ((IPEndPoint)_listener.LocalEndpoint).Port;
            _acceptor = new Thread(Accept) { IsBackground = true, Name = "Telemetry accept" };
            _acceptor.Start();
        }

        public int Port { get; }

        public IPAddress Address => ((IPEndPoint)_listener.LocalEndpoint).Address;

        /// <summary>Lines watchers sent, with the watcher's id, waiting for the main thread.</summary>
        public ConcurrentQueue<(int Watcher, string Line)> Incoming { get; } = new ConcurrentQueue<(int, string)>();

        public long Dropped => Interlocked.Read(ref _dropped);

        public int WatcherCount
        {
            get
            {
                lock (_gate)
                {
                    return _watchers.Count;
                }
            }
        }

        /// <summary>To everybody who watches. An event from before anybody did is kept for the first who does.</summary>
        public void Broadcast(string line, bool isEvent = false)
        {
            lock (_gate)
            {
                if (isEvent && _nextId == 0 && _unheard.Count < MostUnheard)
                {
                    _unheard.Add(line);
                }
                foreach (Watcher watcher in _watchers)
                {
                    Send(watcher, line);
                }
            }
        }

        public void SendTo(int watcherId, string line)
        {
            lock (_gate)
            {
                foreach (Watcher watcher in _watchers)
                {
                    if (watcher.Id == watcherId)
                    {
                        Send(watcher, line);
                    }
                }
            }
        }

        public void SendToOthers(int watcherId, string line)
        {
            lock (_gate)
            {
                foreach (Watcher watcher in _watchers)
                {
                    if (watcher.Id != watcherId)
                    {
                        Send(watcher, line);
                    }
                }
            }
        }

        private void Send(Watcher watcher, string line)
        {
            if (!watcher.Outgoing.TryAdd(line))
            {
                Interlocked.Increment(ref _dropped);
            }
        }

        private void Accept()
        {
            while (!_stopping)
            {
                TcpClient client;
                try
                {
                    client = _listener.AcceptTcpClient();
                }
                catch (Exception exception) when (exception is SocketException or ObjectDisposedException or InvalidOperationException)
                {
                    return; // stopped
                }
                Watcher watcher;
                lock (_gate)
                {
                    if (_watchers.Count >= MostWatchers || _stopping)
                    {
                        client.Close();
                        continue;
                    }
                    watcher = new Watcher(++_nextId, client);
                    // The hello goes first, before any broadcast can reach this watcher's queue.
                    watcher.Outgoing.Add(_hello());
                    foreach (string line in _unheard)
                    {
                        Send(watcher, line);
                    }
                    _unheard.Clear();
                    _watchers.Add(watcher);
                }
                new Thread(() => Write(watcher)) { IsBackground = true, Name = "Telemetry write " + watcher.Id }.Start();
                new Thread(() => Read(watcher)) { IsBackground = true, Name = "Telemetry read " + watcher.Id }.Start();
            }
        }

        private void Write(Watcher watcher)
        {
            try
            {
                Stream stream = watcher.Client.GetStream();
                foreach (string line in watcher.Outgoing.GetConsumingEnumerable())
                {
                    byte[] bytes = Encoding.UTF8.GetBytes(line + "\n");
                    stream.Write(bytes, 0, bytes.Length);
                }
            }
            catch (Exception exception) when (exception is IOException or ObjectDisposedException or InvalidOperationException)
            {
                // The watcher went away.
            }
            Drop(watcher);
        }

        private void Read(Watcher watcher)
        {
            try
            {
                using StreamReader reader = new StreamReader(watcher.Client.GetStream(), new UTF8Encoding(false));
                while (!_stopping)
                {
                    string? line = reader.ReadLine();
                    if (line == null)
                    {
                        break;
                    }
                    if (line.Length > 0 && line.Length <= LongestLine)
                    {
                        Incoming.Enqueue((watcher.Id, line));
                    }
                }
            }
            // ArgumentException: the connection closed before this thread opened its reader ("Stream was not
            // readable": the hub stopped, or the writer dropped the watcher first). A race, so it showed only now and
            // then, as a logged exception failing whatever test ran (seen in CI).
            catch (Exception exception) when (exception is IOException or ObjectDisposedException or InvalidOperationException or ArgumentException)
            {
                // The watcher went away.
            }
            Drop(watcher);
        }

        private void Drop(Watcher watcher)
        {
            lock (_gate)
            {
                if (!_watchers.Remove(watcher))
                {
                    return;
                }
            }
            watcher.Close();
        }

        public void Dispose()
        {
            _stopping = true;
            _listener.Stop();
            List<Watcher> watchers;
            lock (_gate)
            {
                watchers = new List<Watcher>(_watchers);
                _watchers.Clear();
            }
            foreach (Watcher watcher in watchers)
            {
                watcher.Close();
            }
        }

        private sealed class Watcher
        {
            public Watcher(int id, TcpClient client)
            {
                Id = id;
                Client = client;
            }

            public int Id { get; }

            public TcpClient Client { get; }

            public BlockingCollection<string> Outgoing { get; } = new BlockingCollection<string>(MostQueuedLines);

            public void Close()
            {
                Outgoing.CompleteAdding();
                Client.Close();
            }
        }
    }
}

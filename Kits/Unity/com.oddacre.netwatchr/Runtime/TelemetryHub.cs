using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using Unity.Profiling;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace OddAcre.NetWatchr
{
    /// <summary>
    /// What a game process tells NetWatchr, and the split logs it keeps of the same: created by <see cref="GameKit"/>
    /// in the editor and in development builds only (this assembly isn't in release builds at all), fed the game's
    /// events and readings, and ticked every frame.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Three ways out, one record shape: a TCP socket on the loopback address (<see cref="TelemetryServer"/>), a
    /// session file in a machine-wide folder so NetWatchr finds the process (<see cref="SessionFile"/>), and one log
    /// file per kind in the process's own folder (<see cref="LogsFolder"/>): <c>play.jsonl</c> (gameplay events),
    /// <c>connections.jsonl</c> (<c>net.*</c>), <c>commands.jsonl</c> (<c>command.*</c>, and every command a watcher
    /// sent), <c>metrics.jsonl</c> (samples, <c>frame.*</c>), <c>problems.jsonl</c> (Unity warnings and errors), and
    /// <c>session.json</c> (who the process is). Finding something means reading the one small file for it.
    /// </para>
    /// <para>
    /// Two ways in, both on the main thread and answered with a <c>result</c> to the watcher that asked:
    /// <c>{"type":"command","requestId":..,"name":..,"args":{..}}</c>, run only if the name is in the game's command
    /// table (what its F1 panel can do; Matt, 2026-12-12: "no back-door business"), and the same with the type
    /// <c>hands</c>, for what a player's hands do (<see cref="KitSteps"/>). Hands are answered when they are done.
    /// </para>
    /// </remarks>
    public sealed class TelemetryHub : IDisposable
    {
        /// <summary>The protocol's version, in every hello and session file. Bump it on any change a watcher would notice.</summary>
        public const int ProtocolVersion = 1;

        /// <summary>Samples per second.</summary>
        public const float SampleRate = 4f;

        private readonly TelemetryIdentity _identity;
        private readonly IReadOnlyDictionary<string, TelemetryCommand> _commands;
        private readonly TelemetryCommandRunner _runCommand;
        private readonly Func<TelemetryReadings> _read;
        private readonly TelemetryServer _server;
        private readonly Dictionary<string, StreamWriter> _files = new Dictionary<string, StreamWriter>();
        private readonly ConcurrentQueue<(string Kind, string Text)> _unityLog = new ConcurrentQueue<(string, string)>();
        private readonly string _hello;
        private double _now;
        private double _nextSample;
        private double _nextFlush;
        private int _frames;
        private float _frameSeconds;
        private float _worstFrame;
        private bool _disposed;
        private readonly string? _container;
        private readonly List<(string Gauge, ProfilerRecorder Recorder, bool Bytes)> _recorders = StartRecorders();
        private double _nextCensus;

        private readonly string _savesTo;
        private readonly KitStepRunner _runStep;

        private TelemetryHub(TelemetryIdentity identity, string sessionsFolder, string logsFolder, IReadOnlyList<TelemetryCommand> commands,
            TelemetryCommandRunner runCommand, Func<TelemetryReadings> read, string? container, int port, string savesTo, KitStepRunner runStep)
        {
            _savesTo = savesTo;
            _runStep = runStep;
            _container = container;
            _identity = identity;
            _commands = commands.ToDictionary(command => command.Name, StringComparer.Ordinal);
            _runCommand = runCommand;
            _read = read;
            LogsFolder = logsFolder;
            Directory.CreateDirectory(logsFolder);
            Directory.CreateDirectory(sessionsFolder);
            _hello = Hello();
            // In a container: the fixed port Docker publishes, from every interface (the host reaches it through Docker's
            // network, not loopback), and the file named for the container (its process id means nothing outside).
            _server = new TelemetryServer(() => _hello, port, anyInterface: container != null);
            SessionFile = Path.Combine(sessionsFolder, (container ?? identity.ProcessId.ToString(CultureInfo.InvariantCulture)) + ".json");
            WriteAtomically(SessionFile, Registration());
            WriteAtomically(Path.Combine(logsFolder, "session.json"), Registration());
            Application.logMessageReceivedThreaded += OnUnityLog;
        }

        /// <summary>
        /// Starts reporting, or returns null when the options turn it off. The commands are the game's command table
        /// (name and what it does); <paramref name="runCommand"/> runs one of them; <paramref name="read"/> gives the
        /// game's readings at each sample; <paramref name="runStep"/> does what a player's hands do.
        /// </summary>
        public static TelemetryHub? Start(TelemetryIdentity identity, TelemetryOptions options, IReadOnlyList<TelemetryCommand> commands,
            TelemetryCommandRunner runCommand, Func<TelemetryReadings> read, string savesTo, KitStepRunner runStep)
        {
            if (!options.Enabled)
            {
                return null;
            }
            string logs = options.LogsFolder ?? Path.Combine(options.LogsRoot, "telemetry", FolderName(identity));
            return new TelemetryHub(identity, options.SessionsFolder, logs, commands, runCommand, read, options.Container, options.Port, savesTo, runStep);
        }

        /// <summary>The loopback port watchers connect to.</summary>
        public int Port => _server.Port;

        /// <summary>Where this process registered itself (deleted when it stops).</summary>
        public string SessionFile { get; }

        /// <summary>This process's split logs.</summary>
        public string LogsFolder { get; }

        /// <summary>Watchers connected now.</summary>
        public int WatcherCount => _server.WatcherCount;

        /// <summary>Lines a slow watcher lost.</summary>
        public long Dropped => _server.Dropped;

        /// <summary>The log file an event of this name goes to: by its prefix, so each file holds one kind of thing.</summary>
        public static string FileFor(string eventName)
        {
            if (eventName.StartsWith("net.", StringComparison.Ordinal))
            {
                return "connections.jsonl";
            }
            if (eventName.StartsWith("command.", StringComparison.Ordinal))
            {
                return "commands.jsonl";
            }
            if (eventName.StartsWith("frame.", StringComparison.Ordinal))
            {
                return "metrics.jsonl";
            }
            return "play.jsonl";
        }

        /// <summary>One of the game's events (what PlayLog logs), at the session's seconds.</summary>
        /// <param name="ago">How many seconds before now it happened.</param>
        public void Event(double seconds, string name, IReadOnlyList<(string Key, object? Value)> fields, double ago = 0.0)
        {
            if (_disposed)
            {
                return;
            }
            string line = TelemetryJson.Line(json =>
            {
                TelemetryJson.Stamp(json, "event", seconds, ago);
                json.WritePropertyName("name");
                json.WriteValue(name);
                TelemetryJson.Fields(json, fields);
            });
            Record(FileFor(name), line, isEvent: true);
        }

        /// <summary>
        /// Every frame, on the main thread: <paramref name="seconds"/> is the session's time (PlayLog's), and
        /// <paramref name="frameSeconds"/> how long this frame took (unscaled). Runs what watchers asked for, records
        /// what Unity logged as a problem, and samples at <see cref="SampleRate"/>.
        /// </summary>
        public void Tick(double seconds, float frameSeconds)
        {
            if (_disposed)
            {
                return;
            }
            _now = seconds;
            _frames++;
            _frameSeconds += frameSeconds;
            _worstFrame = Math.Max(_worstFrame, frameSeconds);

            while (_unityLog.TryDequeue(out (string Kind, string Text) entry))
            {
                Problem(entry.Kind, entry.Text);
            }
            while (_server.Incoming.TryDequeue(out (int Watcher, string Line) request))
            {
                Answer(request.Watcher, request.Line);
            }
            if (seconds >= _nextSample)
            {
                _nextSample = seconds + 1.0 / SampleRate;
                Sample();
            }
            if (seconds >= _nextFlush)
            {
                _nextFlush = seconds + 1.0;
                foreach (StreamWriter file in _files.Values)
                {
                    file.Flush();
                }
            }
        }

        /// <summary>
        /// Unity's own memory counters, by kind (a 3-hour soak: a client's native memory grew
        /// 13 MB a minute while managed memory stayed flat, and nothing said which kind). Most are only counted in
        /// development builds, which every playtest and soak runs; a counter a build doesn't have is left out.
        /// </summary>
        private static readonly (string Gauge, string Counter, bool Bytes)[] Counters =
        {
            ("memory.totalUsedMB", "Total Used Memory", true),
            ("memory.systemUsedMB", "System Used Memory", true),
            ("memory.gfxUsedMB", "Gfx Used Memory", true),
            ("memory.audioUsedMB", "Audio Used Memory", true),
            ("memory.physicsUsedMB", "Physics Used Memory", true),
            ("memory.textureMB", "Texture Memory", true),
            ("memory.meshMB", "Mesh Memory", true),
            ("memory.materialMB", "Material Memory", true),
            ("memory.animationClipMB", "AnimationClip Memory", true),
            ("memory.audioClipMB", "AudioClip Memory", true),
            ("count.objects", "Object Count", false),
            ("count.gameObjects", "Game Object Count", false),
            ("count.sceneObjects", "Scene Object Count", false),
            ("count.assets", "Asset Count", false),
            ("count.textures", "Texture Count", false),
            ("count.meshes", "Mesh Count", false),
            ("count.materials", "Material Count", false),
            ("count.animationClips", "AnimationClip Count", false),
            ("count.audioClips", "AudioClip Count", false),
        };

        /// <summary>How often the census of live objects by type runs: it walks every object, so not four times a second.</summary>
        public const double CensusSeconds = 30.0;

        /// <summary>How many types the census names; the rest are only in its total.</summary>
        public const int CensusTypes = 20;

        private static List<(string Gauge, ProfilerRecorder Recorder, bool Bytes)> StartRecorders()
        {
            List<(string, ProfilerRecorder, bool)> recorders = new List<(string, ProfilerRecorder, bool)>();
            foreach ((string gauge, string counter, bool bytes) in Counters)
            {
                recorders.Add((gauge, ProfilerRecorder.StartNew(ProfilerCategory.Memory, counter), bytes));
            }
            return recorders;
        }

        /// <summary>
        /// Every loaded object (assets, scene objects and hidden ones alike) counted by type: the most numerous
        /// <see cref="CensusTypes"/> as <c>objects.&lt;Type&gt;</c>, and <c>objects.total</c>. A type whose count only
        /// climbs over a session is what's leaking.
        /// </summary>
        public static IEnumerable<(string Gauge, int Count)> Census()
        {
            UnityEngine.Object[] all = Resources.FindObjectsOfTypeAll<UnityEngine.Object>();
            yield return ("objects.total", all.Length);
            foreach (IGrouping<string, UnityEngine.Object> type in all.GroupBy(each => each.GetType().Name)
                .OrderByDescending(group => group.Count()).ThenBy(group => group.Key, StringComparer.Ordinal).Take(CensusTypes))
            {
                yield return ("objects." + type.Key, type.Count());
            }
        }

        private static IEnumerable<(string Name, long Bytes)> Memory()
        {
            yield return ("memory.managedMB", GC.GetTotalMemory(false));
            yield return ("memory.monoHeapMB", UnityEngine.Profiling.Profiler.GetMonoHeapSizeLong());
            yield return ("memory.allocatedMB", UnityEngine.Profiling.Profiler.GetTotalAllocatedMemoryLong());
            yield return ("memory.reservedMB", UnityEngine.Profiling.Profiler.GetTotalReservedMemoryLong());
        }

        private void Sample()
        {
            TelemetryReadings readings = _read();
            bool census = _now >= _nextCensus;
            if (census)
            {
                _nextCensus = _now + CensusSeconds;
            }
            float fps = _frameSeconds > 0f ? _frames / _frameSeconds : 0f;
            float worstMs = _worstFrame * 1000f;
            _frames = 0;
            _frameSeconds = 0f;
            _worstFrame = 0f;
            string line = TelemetryJson.Line(json =>
            {
                TelemetryJson.Stamp(json, "sample", _now);
                json.WritePropertyName("fps");
                json.WriteValue(Math.Round(fps, 1, MidpointRounding.AwayFromZero));
                json.WritePropertyName("worstFrameMs");
                json.WriteValue(Math.Round(worstMs, 1, MidpointRounding.AwayFromZero));
                json.WritePropertyName("watchers");
                json.WriteValue(_server.WatcherCount);
                json.WritePropertyName("gauges");
                json.WriteStartObject();
                foreach (KeyValuePair<string, double> gauge in readings.Gauges)
                {
                    json.WritePropertyName(gauge.Key);
                    TelemetryJson.Value(json, gauge.Value);
                }
                // Every process's memory (a soak's clients grew 12 MB a minute and telemetry couldn't say
                // where): live managed objects, the managed heap, and Unity's own allocated and reserved memory.
                foreach ((string name, long bytes) in Memory())
                {
                    json.WritePropertyName(name);
                    TelemetryJson.Value(json, Math.Round(bytes / 1048576.0, 1, MidpointRounding.AwayFromZero));
                }
                foreach ((string gauge, ProfilerRecorder recorder, bool bytes) in _recorders)
                {
                    if (!recorder.Valid)
                    {
                        continue;
                    }
                    json.WritePropertyName(gauge);
                    long value = recorder.LastValue;
                    TelemetryJson.Value(json, bytes ? (object)Math.Round(value / 1048576.0, 1, MidpointRounding.AwayFromZero) : value);
                }
                if (census)
                {
                    foreach ((string gauge, int count) in Census())
                    {
                        json.WritePropertyName(gauge);
                        TelemetryJson.Value(json, count);
                    }
                }
                json.WriteEndObject();
                json.WritePropertyName("connections");
                json.WriteStartArray();
                foreach (TelemetryConnection connection in readings.Connections)
                {
                    json.WriteStartObject();
                    json.WritePropertyName("id");
                    json.WriteValue(connection.Id);
                    json.WritePropertyName("rttMs");
                    json.WriteValue(Math.Round(connection.RoundTripMs, 1, MidpointRounding.AwayFromZero));
                    json.WriteEndObject();
                }
                json.WriteEndArray();
                json.WritePropertyName("settings");
                json.WriteStartObject();
                foreach (KeyValuePair<string, int> setting in readings.Settings ?? new Dictionary<string, int>())
                {
                    json.WritePropertyName(setting.Key);
                    json.WriteValue(setting.Value);
                }
                json.WriteEndObject();
            });
            Record("metrics.jsonl", line);
        }

        /// <summary>A watcher's line: a command from the table or a step for the hands runs; anything else is refused. All are recorded.</summary>
        private void Answer(int watcher, string request)
        {
            string requestId = string.Empty;
            string name = string.Empty;
            Dictionary<string, int> arguments = new Dictionary<string, int>();
            TelemetryCommandOutcome outcome;
            try
            {
                JObject message = JObject.Parse(request);
                requestId = message.Value<string>("requestId") ?? string.Empty;
                name = message.Value<string>("name") ?? string.Empty;
                string type = message.Value<string>("type") ?? string.Empty;
                if (type == "hands")
                {
                    Dictionary<string, string> values = (message["args"] as JObject)?.Properties()
                        .ToDictionary(each => each.Name, each => each.Value.ToString(), StringComparer.Ordinal) ?? new Dictionary<string, string>();
                    _runStep(name, values, done => Reply(watcher, requestId, "hands." + name, values, done));
                    return;
                }
                if (type != "command")
                {
                    outcome = TelemetryCommandOutcome.Refused("only commands and hands are accepted");
                }
                else if (!_commands.TryGetValue(name, out TelemetryCommand? command))
                {
                    outcome = TelemetryCommandOutcome.Refused("not in the command table");
                }
                else
                {
                    if (message["args"] is JObject args)
                    {
                        foreach (JProperty argument in args.Properties())
                        {
                            arguments[argument.Name] = argument.Value.ToObject<int>();
                        }
                    }
                    // Only the arguments the table declares, in their ranges; the rest take their defaults.
                    string? wrong = command.Check(arguments);
                    outcome = wrong != null ? TelemetryCommandOutcome.Refused(wrong) : _runCommand(name, command.WithDefaults(arguments));
                }
            }
            catch (Exception exception) when (exception is JsonException or FormatException or InvalidCastException or OverflowException or ArgumentException)
            {
                outcome = TelemetryCommandOutcome.Refused("not a readable command");
            }
            Reply(watcher, requestId, name, arguments, outcome);
        }

        private void Reply<T>(int watcher, string requestId, string name, IReadOnlyDictionary<string, T> arguments, TelemetryCommandOutcome outcome)
        {
            if (_disposed)
            {
                return;
            }
            string result = TelemetryJson.Line(json =>
            {
                TelemetryJson.Stamp(json, "result", _now);
                json.WritePropertyName("requestId");
                json.WriteValue(requestId);
                json.WritePropertyName("name");
                json.WriteValue(name);
                json.WritePropertyName("ran");
                json.WriteValue(outcome.Ran);
                json.WritePropertyName("message");
                json.WriteValue(outcome.Message);
            });
            _server.SendTo(watcher, result);
            string asked = TelemetryJson.Line(json =>
            {
                TelemetryJson.Stamp(json, "request", _now);
                json.WritePropertyName("watcher");
                json.WriteValue(watcher);
                json.WritePropertyName("name");
                json.WriteValue(name);
                json.WritePropertyName("args");
                json.WriteStartObject();
                foreach (KeyValuePair<string, T> argument in arguments)
                {
                    json.WritePropertyName(argument.Key);
                    TelemetryJson.Value(json, argument.Value);
                }
                json.WriteEndObject();
                json.WritePropertyName("ran");
                json.WriteValue(outcome.Ran);
                json.WritePropertyName("message");
                json.WriteValue(outcome.Message);
            });
            Write("commands.jsonl", asked);
            // The one who asked has the answer; the others hear that it was asked.
            _server.SendToOthers(watcher, asked);
        }

        private void Problem(string kind, string text)
        {
            string line = TelemetryJson.Line(json =>
            {
                TelemetryJson.Stamp(json, "problem", _now);
                json.WritePropertyName("kind");
                json.WriteValue(kind);
                json.WritePropertyName("text");
                json.WriteValue(text);
            });
            Record("problems.jsonl", line);
        }

        private void OnUnityLog(string condition, string stackTrace, LogType type)
        {
            string? kind = type switch
            {
                LogType.Warning => "warning",
                LogType.Error => "error",
                LogType.Assert => "assert",
                LogType.Exception => "exception",
                _ => null,
            };
            if (kind != null && !_disposed)
            {
                string text = type == LogType.Exception && stackTrace.Length > 0 ? condition + "\n" + stackTrace : condition;
                _unityLog.Enqueue((kind, text));
            }
        }

        /// <summary>To the watchers and to its file.</summary>
        private void Record(string file, string line, bool isEvent = false)
        {
            _server.Broadcast(line, isEvent);
            Write(file, line);
        }

        private void Write(string file, string line)
        {
            if (!_files.TryGetValue(file, out StreamWriter? writer))
            {
                writer = new StreamWriter(Path.Combine(LogsFolder, file), true, new UTF8Encoding(false));
                _files[file] = writer;
            }
            writer.WriteLine(line);
        }

        private string Hello()
        {
            return TelemetryJson.Line(json =>
            {
                TelemetryJson.Stamp(json, "hello", 0);
                Identity(json);
                json.WritePropertyName("kit");
                json.WriteStartObject();
                json.WritePropertyName("version");
                json.WriteValue(GameKit.Version);
                json.WritePropertyName("savesTo");
                json.WriteValue(_savesTo);
                json.WritePropertyName("can");
                json.WriteStartArray();
                foreach (string step in KitSteps.Names)
                {
                    json.WriteValue(step);
                }
                json.WriteEndArray();
                json.WriteEndObject();
                json.WritePropertyName("commands");
                json.WriteStartArray();
                foreach (TelemetryCommand command in _commands.Values.OrderBy(each => each.Name, StringComparer.Ordinal))
                {
                    json.WriteStartObject();
                    json.WritePropertyName("name");
                    json.WriteValue(command.Name);
                    json.WritePropertyName("description");
                    json.WriteValue(command.Description);
                    json.WritePropertyName("runsOn");
                    json.WriteValue(command.RunsOn == TelemetryCommandPlace.Here ? "here" : "server");
                    json.WritePropertyName("args");
                    json.WriteStartArray();
                    foreach (TelemetryArgument argument in command.Arguments)
                    {
                        json.WriteStartObject();
                        json.WritePropertyName("name");
                        json.WriteValue(argument.Name);
                        json.WritePropertyName("label");
                        json.WriteValue(argument.Label);
                        json.WritePropertyName("min");
                        json.WriteValue(argument.Min);
                        json.WritePropertyName("max");
                        json.WriteValue(argument.Max);
                        json.WritePropertyName("default");
                        json.WriteValue(argument.Default);
                        json.WritePropertyName("step");
                        json.WriteValue(argument.Step);
                        json.WritePropertyName("presets");
                        json.WriteStartArray();
                        foreach (int preset in argument.Presets ?? Array.Empty<int>())
                        {
                            json.WriteValue(preset);
                        }
                        json.WriteEndArray();
                        json.WritePropertyName("options");
                        json.WriteStartArray();
                        foreach (string option in argument.Options ?? Array.Empty<string>())
                        {
                            json.WriteValue(option);
                        }
                        json.WriteEndArray();
                        json.WriteEndObject();
                    }
                    json.WriteEndArray();
                    json.WriteEndObject();
                }
                json.WriteEndArray();
            });
        }

        private string Registration()
        {
            return TelemetryJson.Line(json =>
            {
                Identity(json);
                json.WritePropertyName("port");
                json.WriteValue(_server.Port);
                if (_container != null)
                {
                    json.WritePropertyName("container");
                    json.WriteValue(_container);
                }
            });
        }

        private void Identity(JsonTextWriter json)
        {
            json.WritePropertyName("protocol");
            json.WriteValue(ProtocolVersion);
            json.WritePropertyName("product");
            json.WriteValue(_identity.Product);
            json.WritePropertyName("version");
            json.WriteValue(_identity.Version);
            json.WritePropertyName("role");
            json.WriteValue(_identity.Role);
            json.WritePropertyName("label");
            json.WriteValue(_identity.Label);
            json.WritePropertyName("pid");
            json.WriteValue(_identity.ProcessId);
            json.WritePropertyName("startedUtc");
            json.WriteValue(_identity.StartedUtc.ToString("yyyy-MM-ddTHH:mm:ss.fffZ", CultureInfo.InvariantCulture));
            json.WritePropertyName("logs");
            json.WriteValue(LogsFolder);
        }

        private static string FolderName(TelemetryIdentity identity)
        {
            string label = string.IsNullOrEmpty(identity.Label) ? string.Empty : "-" + Safe(identity.Label!);
            return identity.StartedUtc.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture) + "-" + identity.Role + label + "-" +
                identity.ProcessId.ToString(CultureInfo.InvariantCulture);
        }

        private static string Safe(string text)
        {
            char[] invalid = Path.GetInvalidFileNameChars();
            return new string(text.Select(c => invalid.Contains(c) || c == ' ' ? '_' : c).ToArray());
        }

        private static void WriteAtomically(string path, string text)
        {
            string temporary = path + ".tmp";
            File.WriteAllText(temporary, text + "\n", new UTF8Encoding(false));
            if (File.Exists(path))
            {
                File.Delete(path);
            }
            File.Move(temporary, path);
        }

        public void Dispose()
        {
            if (_disposed)
            {
                return;
            }
            _disposed = true;
            Application.logMessageReceivedThreaded -= OnUnityLog;
            foreach ((_, ProfilerRecorder recorder, _) in _recorders)
            {
                recorder.Dispose();
            }
            _server.Dispose();
            foreach (StreamWriter file in _files.Values)
            {
                file.Dispose();
            }
            _files.Clear();
            try
            {
                File.Delete(SessionFile);
            }
            catch (IOException)
            {
                // NetWatchr treats a session file whose process has gone as ended.
            }
        }
    }
}

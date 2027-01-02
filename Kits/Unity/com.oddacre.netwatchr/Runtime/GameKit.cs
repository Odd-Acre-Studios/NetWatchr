using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using UnityEngine;
using Debug = UnityEngine.Debug;

namespace OddAcre.NetWatchr
{
    /// <summary>What only the game knows, for <see cref="GameKit.Start"/>.</summary>
    /// <param name="Role">server, client, host or local.</param>
    /// <param name="Commands">The game's own command table, what its F1 panel can do. The kit adds <c>app.quit</c>.</param>
    /// <param name="Run">Runs one of them, on the main thread.</param>
    /// <param name="SavesTo">
    /// The folder the game really saves in now. Started with <c>-saveFolder FOLDER</c>, it has to be that one, or NetWatchr refuses
    /// to play the game: it would play in the saves of whoever uses this computer.
    /// </param>
    public sealed record KitGame(string Role, string SavesTo, IReadOnlyList<TelemetryCommand> Commands, TelemetryCommandRunner Run)
    {
        /// <summary>The name NetWatchr gave this process (client1), if any.</summary>
        public string? Label { get; init; }

        /// <summary>What the game measures at each sample, if anything.</summary>
        public Func<TelemetryReadings>? Read { get; init; }

        /// <summary>The time the game's own log counts in; without it, the time since the game started.</summary>
        public Func<double>? Seconds { get; init; }
    }

    /// <summary>
    /// NetWatchr's part of a game: it reports to NetWatchr, and in a run NetWatchr started (<c>-netwatchrRun FOLDER</c>) it also plays
    /// with <see cref="Hands"/>, takes pictures and keeps the game silent. Only in the editor and in development builds: a
    /// release has none of it, opens no port and takes no orders.
    /// </summary>
    [DefaultExecutionOrder(-10000)]
    public sealed class GameKit : MonoBehaviour
    {
        public const string Version = "0.3.0";
        public const string Quit = "app.quit";

        /// <summary>How long a game gets to show that it heard a click.</summary>
        private const float Reaction = 1f;

        private readonly Queue<(string Name, IReadOnlyDictionary<string, string> Values, Action<TelemetryCommandOutcome> Done)> _waiting =
            new Queue<(string, IReadOnlyDictionary<string, string>, Action<TelemetryCommandOutcome>)>();
        private readonly Stack<IEnumerator> _doing = new Stack<IEnumerator>();
        private KitGame _game = null!;
        private TelemetryHub _hub = null!;
        private Hands? _hands;
        private Action<TelemetryCommandOutcome>? _done;
        private int _pictures;
        private int _events;
        private string _answer = string.Empty;
        private bool _isConsoleOurs;

        /// <summary>The folder of the run NetWatchr started this game for, or null when a person plays it.</summary>
        public static string? RunFolder { get; } = Argument("-netwatchrRun");

        /// <summary>
        /// Starts reporting, once, as early as the game can. Null when <c>-telemetry off</c> says so, and in the editor's batch
        /// mode without <c>-telemetry on</c>. Throws what a wrong argument or a taken port throws.
        /// </summary>
        public static GameKit? Start(KitGame game)
        {
            if (game.Commands.Any(each => each.Name == Quit))
            {
                throw new ArgumentException("The kit has " + Quit + " itself: take it out of the game's commands.", nameof(game));
            }
            List<TelemetryCommand> commands = new List<TelemetryCommand>(game.Commands) { new TelemetryCommand(Quit, "Quit the game", TelemetryCommandPlace.Here) };
            string logs = Path.GetDirectoryName(Application.consoleLogPath) is { Length: > 0 } folder ? folder : Application.persistentDataPath;
            TelemetryOptions options = TelemetryOptions.Parse(Environment.GetCommandLineArgs(), !(Application.isEditor && Application.isBatchMode), logs);
            GameObject holder = new GameObject("NetWatchr kit") { hideFlags = HideFlags.DontSave };
            GameKit kit = holder.AddComponent<GameKit>();
            try
            {
                using Process process = Process.GetCurrentProcess();
                TelemetryIdentity identity = new TelemetryIdentity(Application.productName, Application.version, game.Role, game.Label, process.Id, DateTime.UtcNow);
                TelemetryHub? hub = TelemetryHub.Start(identity, options, commands, kit.Run, game.Read ?? (() => TelemetryReadings.None), Path.GetFullPath(game.SavesTo), kit.Ask);
                if (hub == null)
                {
                    Destroy(holder);
                    return null;
                }
                kit._game = game;
                kit._hub = hub;
            }
            catch
            {
                Destroy(holder);
                throw;
            }
            if (RunFolder != null)
            {
                Application.logMessageReceived += kit.Heard;
            }
            if (Application.isPlaying)
            {
                DontDestroyOnLoad(holder);
            }
            return kit;
        }

        /// <summary>This process's split logs.</summary>
        public string LogsFolder => _hub.LogsFolder;

        public int Port => _hub.Port;

        /// <summary>One of the game's events, which NetWatchr shows and a run can wait for.</summary>
        public void Event(string name, params (string Key, object? Value)[] fields) => EventAt(Now, name, fields);

        /// <summary>An event that happened before now, at this time of <see cref="KitGame.Seconds"/>: what the game logged before it had the kit.</summary>
        public void EventAt(double seconds, string name, params (string Key, object? Value)[] fields)
        {
            _events++;
            _hub.Event(seconds, name, fields, Math.Max(0.0, Now - seconds));
        }

        private double Now => _game.Seconds?.Invoke() ?? Time.realtimeSinceStartupAsDouble;

        private TelemetryCommandOutcome Run(string name, IReadOnlyDictionary<string, int> arguments)
        {
            if (name != Quit)
            {
                return _game.Run(name, arguments);
            }
            Application.Quit();
            return new TelemetryCommandOutcome(true, "quitting");
        }

        private void Ask(string name, IReadOnlyDictionary<string, string> values, Action<TelemetryCommandOutcome> done)
        {
            if (RunFolder == null)
            {
                done(TelemetryCommandOutcome.Refused("somebody may be playing this game: only one that drive started can be played by steps"));
                return;
            }
            _waiting.Enqueue((name, values, done));
        }

        private void Update()
        {
            Hush();
            if (_isConsoleOurs)
            {
                _isConsoleOurs = false;
                Debug.developerConsoleVisible = false;
            }
            _hub.Tick(Now, Time.unscaledDeltaTime);
            if (_done == null && _waiting.Count > 0)
            {
                (string name, IReadOnlyDictionary<string, string> values, Action<TelemetryCommandOutcome> done) = _waiting.Dequeue();
                _done = done;
                if (name == "shot")
                {
                    StartCoroutine(Picture());
                    return;
                }
                _answer = TelemetryCommandOutcome.Done.Message;
                Step(() =>
                {
                    IEnumerator step = KitSteps.Start(_hands ??= new Hands(), name, values);
                    _doing.Push(name == "type" || (name == "click" && values.ContainsKey("words")) ? Watched(_hands, step, name == "type") : step);
                });
            }
            if (_doing.Count > 0)
            {
                Step(Continue);
            }
        }

        private void LateUpdate() => Hush();

        /// <summary>
        /// A game can take a click or letters and do nothing with them, when its screen isn't listening yet, say. That may be right, so it isn't a failure, but
        /// whoever reads the answer hears it.
        /// </summary>
        private IEnumerator Watched(Hands hands, IEnumerator step, bool isTyping)
        {
            // A click moves the mouse first, which may change words too. Letters have no such moment.
            string before = isTyping ? Words.All() : string.Empty;
            int events = _events;
            hands.Pressing = () => (before, events) = (Words.All(), _events);
            yield return step;
            hands.Pressing = null;
            float end = Time.realtimeSinceStartup + Reaction;
            while (_events == events && Words.All() == before)
            {
                if (Time.realtimeSinceStartup >= end)
                {
                    _answer = (isTyping ? "typed" : "pressed") + ", but in " + Reaction.ToString("0", System.Globalization.CultureInfo.InvariantCulture) + " s no words changed and the game logged no event";
                    yield break;
                }
                yield return null;
            }
        }

        /// <summary>Goes on to where the step next waits for a frame.</summary>
        private void Continue()
        {
            while (_doing.Count > 0)
            {
                if (!_doing.Peek().MoveNext())
                {
                    _doing.Pop();
                }
                else if (_doing.Peek().Current is IEnumerator within)
                {
                    _doing.Push(within);
                }
                else
                {
                    return;
                }
            }
            Finish(new TelemetryCommandOutcome(true, _answer));
        }

        private void Step(Action what)
        {
            try
            {
                what();
            }
            catch (HandsFailedException failed)
            {
                _doing.Clear();
                Finish(TelemetryCommandOutcome.Refused(failed.Message));
            }
            catch (Exception exception)
            {
                // Whoever asked gets an answer, whatever went wrong, and the log keeps where.
                Debug.LogException(exception);
                _doing.Clear();
                Finish(TelemetryCommandOutcome.Refused("the kit failed: " + exception.Message));
            }
        }

        private void Finish(TelemetryCommandOutcome outcome)
        {
            Action<TelemetryCommandOutcome>? done = _done;
            _done = null;
            done?.Invoke(outcome);
        }

        private IEnumerator Picture()
        {
            yield return new WaitForEndOfFrame();
            Texture2D picture = ScreenCapture.CaptureScreenshotAsTexture();
            string folder = Path.Combine(RunFolder!, "shots");
            string file = Path.Combine(folder, "shot-" + (++_pictures).ToString("000", System.Globalization.CultureInfo.InvariantCulture) + ".png");
            TelemetryCommandOutcome outcome;
            try
            {
                Directory.CreateDirectory(folder);
                File.WriteAllBytes(file, picture.EncodeToPNG());
                outcome = new TelemetryCommandOutcome(true, file);
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                outcome = TelemetryCommandOutcome.Refused(exception.Message);
            }
            Destroy(picture);
            Finish(outcome);
        }

        /// <summary>A game nobody sees makes no sound, whatever its own settings say.</summary>
        private static void Hush()
        {
            if (RunFolder == null)
            {
                return;
            }
            AudioListener.volume = 0f;
            foreach (AudioSource source in FindObjectsByType<AudioSource>(FindObjectsInactive.Exclude))
            {
                source.mute |= source.ignoreListenerVolume;
            }
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void HushFirst()
        {
            if (RunFolder != null)
            {
                AudioListener.volume = 0f;
            }
        }

        /// <summary>
        /// Unity complains once that it can't read the real mouse on a desktop nobody sees, and opens its error console over the game.
        /// That error is the run's, so the console goes; any other opens it as always, and stands in the pictures.
        /// </summary>
        private void Heard(string message, string trace, LogType type) => _isConsoleOurs |= message.StartsWith("Failed to get first mouse position", StringComparison.Ordinal);

        private void OnDestroy()
        {
            Application.logMessageReceived -= Heard;
            _hands?.Dispose();
            _hub?.Dispose();
        }

        private static string? Argument(string name)
        {
            string[] given = Environment.GetCommandLineArgs();
            int at = Array.FindIndex(given, each => string.Equals(each, name, StringComparison.OrdinalIgnoreCase));
            return at >= 0 && at + 1 < given.Length ? given[at + 1] : null;
        }
    }
}

using System;
using System.Collections.Generic;
using System.Linq;

namespace OddAcre.NetWatchr
{
    /// <summary>Who this process is: what NetWatchr shows it as, and what its session file and hello carry.</summary>
    /// <param name="Product">The game (Application.productName).</param>
    /// <param name="Version">The game's version.</param>
    /// <param name="Role">server, client, host or local.</param>
    /// <param name="Label">The name NetWatchr gives it (client1), if any.</param>
    public sealed record TelemetryIdentity(string Product, string Version, string Role, string? Label, int ProcessId, DateTime StartedUtc);

    /// <summary>One connection as this process sees it: the server reports one per client; a client its own.</summary>
    public sealed record TelemetryConnection(int Id, float RoundTripMs);

    /// <summary>
    /// What the game measures at each sample, beyond what the hub measures itself (frame rate): named numbers
    /// (<c>players</c>, <c>emulatedLatencyMs</c>) and the connections.
    /// </summary>
    /// <remarks>
    /// <see cref="Settings"/> are the current values of the command table's arguments, as <c>command.argument</c>
    /// (<c>net.emulate.latencyMs</c>), however they were set: NetWatchr's controls follow them, so a change made in F1
    /// shows there too (Matt, 2026-12-13).
    /// </remarks>
    public sealed record TelemetryReadings(IReadOnlyDictionary<string, double> Gauges, IReadOnlyList<TelemetryConnection> Connections,
        IReadOnlyDictionary<string, int>? Settings = null)
    {
        public static readonly TelemetryReadings None =
            new TelemetryReadings(new Dictionary<string, double>(), Array.Empty<TelemetryConnection>());
    }

    /// <summary>Where a command runs: on the server (a client sends it through its player), or in the process it's sent to.</summary>
    public enum TelemetryCommandPlace
    {
        Server,
        Here,
    }

    /// <summary>
    /// A whole-number argument of a command: its range, the value it takes when it isn't given, and how a control shows
    /// it. <paramref name="Step"/> is what a slider snaps to (any value in range is still accepted); <paramref name="Presets"/>
    /// are the values tested most, offered as buttons; <paramref name="Options"/> names each value from <paramref name="Min"/>
    /// up, for a choice (Off, On), shown as buttons.
    /// </summary>
    public sealed record TelemetryArgument(string Name, string Label, int Min, int Max, int Default, int Step = 1,
        IReadOnlyList<int>? Presets = null, IReadOnlyList<string>? Options = null);

    /// <summary>
    /// One entry of a game's command table (the one its F1 panel uses): what it's called and does, where it runs, and
    /// its arguments. NetWatchr builds its controls from these and can send nothing else.
    /// </summary>
    public sealed record TelemetryCommand(string Name, string Description, TelemetryCommandPlace RunsOn, IReadOnlyList<TelemetryArgument> Arguments)
    {
        public TelemetryCommand(string name, string description, TelemetryCommandPlace runsOn = TelemetryCommandPlace.Server)
            : this(name, description, runsOn, Array.Empty<TelemetryArgument>())
        {
        }

        /// <summary>Why these arguments can't be used (one the table doesn't declare, or out of range), or null.</summary>
        public string? Check(IReadOnlyDictionary<string, int> arguments)
        {
            foreach (KeyValuePair<string, int> given in arguments)
            {
                TelemetryArgument? declared = Arguments.FirstOrDefault(each => each.Name == given.Key);
                if (declared == null)
                {
                    return "no argument " + given.Key;
                }
                if (given.Value < declared.Min || given.Value > declared.Max)
                {
                    return given.Key + " must be from " + declared.Min + " to " + declared.Max;
                }
            }
            return null;
        }

        /// <summary>The arguments given, with every declared one not given at its default.</summary>
        public IReadOnlyDictionary<string, int> WithDefaults(IReadOnlyDictionary<string, int> arguments)
        {
            Dictionary<string, int> all = new Dictionary<string, int>(arguments);
            foreach (TelemetryArgument argument in Arguments)
            {
                if (!all.ContainsKey(argument.Name))
                {
                    all[argument.Name] = argument.Default;
                }
            }
            return all;
        }
    }

    /// <summary>What running a command did: whether it ran, and why not if it didn't.</summary>
    public sealed record TelemetryCommandOutcome(bool Ran, string Message)
    {
        public static TelemetryCommandOutcome Done => new TelemetryCommandOutcome(true, "ran");

        public static TelemetryCommandOutcome Refused(string why) => new TelemetryCommandOutcome(false, why);
    }

    /// <summary>
    /// Runs one command from the game's own command table, the one its F1 panel uses, on the main thread. NetWatchr
    /// can ask for nothing else: names that aren't in the table are refused before this is called.
    /// </summary>
    public delegate TelemetryCommandOutcome TelemetryCommandRunner(string name, IReadOnlyDictionary<string, int> arguments);

    /// <summary>Does one step with a player's hands, over some frames, and says how it went when it is done.</summary>
    public delegate void KitStepRunner(string name, IReadOnlyDictionary<string, string> values, Action<TelemetryCommandOutcome> done);
}

using System.Globalization;
using System.Text.Json;

namespace NetWatchr.Core.Telemetry;

/// <summary>
/// One line a game process sent (protocol 1: the Odd Acre template's OddAcre.Proto.Telemetry, Docs/TECHARCH.md):
/// a <see cref="Hello"/> first, then <see cref="GameEvent"/>s, <see cref="Sample"/>s and <see cref="CommandResult"/>s.
/// </summary>
public abstract record TelemetryMessage(double Seconds)
{
    /// <summary>The protocol this NetWatchr reads. A game with another one is shown, not read.</summary>
    public const int Protocol = 1;
}

/// <summary>Who the process is and what it can be asked to do (its F1 command table).</summary>
public sealed record Hello(int ProtocolVersion, string Product, string Version, string Role, string? Label, int ProcessId,
    DateTimeOffset StartedUtc, string LogsFolder, IReadOnlyList<CommandInfo> Commands) : TelemetryMessage(0)
{
    /// <summary>The kit in the game, or null for a game that still has telemetry of its own.</summary>
    public KitInfo? Kit { get; init; }
}

/// <summary>NetWatchr's kit inside a game: its version, the folder the game saves in, and the steps its hands can do.</summary>
public sealed record KitInfo(string Version, string SavesTo, IReadOnlyList<string> Can)
{
    /// <summary>The line asking the hands for a step. Answered with a <see cref="CommandResult"/> once it is done.</summary>
    public static string Request(string requestId, string step, IReadOnlyDictionary<string, string> values) =>
        JsonSerializer.Serialize(new { type = "hands", requestId, name = step, args = values });
}

/// <summary>
/// One entry of the game's command table (what its F1 panel can do): where it runs (on the server, or in the process
/// it's sent to) and its whole-number arguments. NetWatchr's controls are made from these, and nothing else is sent.
/// </summary>
public sealed record CommandInfo(string Name, string Description, bool RunsHere = false, IReadOnlyList<ArgumentInfo>? Arguments = null)
{
    public IReadOnlyList<ArgumentInfo> Args => Arguments ?? [];

    /// <summary>Why these values can't be sent (an argument the command doesn't have, or out of its range), or null.</summary>
    public string? Check(IReadOnlyDictionary<string, int> values)
    {
        foreach ((string name, int value) in values)
        {
            if (Args.FirstOrDefault(a => a.Name == name) is not { } argument)
                return Name + " has no argument " + name;
            if (value < argument.Min || value > argument.Max)
                return string.Create(CultureInfo.InvariantCulture, $"{name} must be from {argument.Min} to {argument.Max}");
        }
        return null;
    }

    /// <summary>The numbers for values given as text, a number or an option's name; returns why they can't be sent, or null.</summary>
    public string? Read(IReadOnlyDictionary<string, string> given, out IReadOnlyDictionary<string, int> values)
    {
        Dictionary<string, int> read = new(StringComparer.Ordinal);
        values = read;
        foreach ((string name, string text) in given)
        {
            if (Args.FirstOrDefault(each => each.Name == name) is not { } argument)
                return Name + " has no argument " + name;
            if (argument.Read(text) is not { } value)
                return argument.Unknown(text);
            read[name] = value;
        }
        return Check(read);
    }

    /// <summary>The line asking a game to run this command.</summary>
    public string Request(string requestId, IReadOnlyDictionary<string, int> values)
    {
        using var buffer = new MemoryStream();
        using (var json = new Utf8JsonWriter(buffer))
        {
            json.WriteStartObject();
            json.WriteString("type", "command");
            json.WriteString("requestId", requestId);
            json.WriteString("name", Name);
            json.WriteStartObject("args");
            foreach (ArgumentInfo argument in Args)
                json.WriteNumber(argument.Name, Math.Clamp(values.TryGetValue(argument.Name, out int value) ? value : argument.Default, argument.Min, argument.Max));
            json.WriteEndObject();
            json.WriteEndObject();
        }
        return System.Text.Encoding.UTF8.GetString(buffer.ToArray());
    }
}

/// <summary>
/// A command's argument: its name, what F1 calls it, its range, its value when it isn't given, the step a slider snaps
/// to, the values tested most (presets) and, for a choice, a name for each value from <see cref="Min"/> up (options).
/// </summary>
public sealed record ArgumentInfo(string Name, string Label, int Min, int Max, int Default, int Step = 1,
    IReadOnlyList<int>? Presets = null, IReadOnlyList<string>? Options = null)
{
    public IReadOnlyList<int> PresetValues => Presets ?? [];

    public IReadOnlyList<string> OptionNames => Options ?? [];

    /// <summary>More names than this (every place in a game) are for typing, not for buttons.</summary>
    public const int MostButtons = 24;

    private const int NamesShown = 10;

    /// <summary>Whether every value in range has a name.</summary>
    public bool HasNames => OptionNames.Count > 0 && OptionNames.Count == Max - Min + 1;

    /// <summary>A choice: one name per value in range, shown as buttons.</summary>
    public bool IsChoice => HasNames && OptionNames.Count <= MostButtons;

    /// <summary>The value somebody means by a number or an option's name, or null.</summary>
    public int? Read(string text)
    {
        if (int.TryParse(text, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out int number))
            return number;
        if (!HasNames)
            return null;
        List<string> names = [.. OptionNames];
        int at = names.IndexOf(text);
        at = at >= 0 ? at : names.FindIndex(each => string.Equals(each, text, StringComparison.OrdinalIgnoreCase));
        return at < 0 ? null : Min + at;
    }

    /// <summary>What to say about a name nothing has: the names that look like it, or the first ones.</summary>
    public string Unknown(string text)
    {
        if (!HasNames)
            return Name + " must be a whole number";
        List<string> alike = OptionNames.Where(each => text.Length > 0 && each.Contains(text, StringComparison.OrdinalIgnoreCase)).ToList();
        IReadOnlyList<string> shown = alike.Count > 0 ? alike : OptionNames;
        return "there is no " + Name + " \"" + text + "\"; there " + (shown.Count == 1 ? "is " : "are ") + string.Join(", ", shown.Take(NamesShown))
            + (shown.Count > NamesShown ? string.Create(CultureInfo.InvariantCulture, $" and {shown.Count - NamesShown} more") : "");
    }

    /// <summary>A range a slider can cover with its steps (latency, loss); otherwise a number box (an id).</summary>
    public bool IsSlider => !IsChoice && Step > 0 && (Max - Min) / Step <= 2000 && (PresetValues.Count > 0 || Step > 1);
}

/// <summary>A gameplay or network event (what the game's PlayLog logs), with its fields as text.</summary>
public sealed record GameEvent(double Seconds, string Name, IReadOnlyList<KeyValuePair<string, string>> Fields) : TelemetryMessage(Seconds)
{
    /// <summary>What another watcher asked of the game, as an event.</summary>
    public const string Asked = "command.asked";

    public string? Field(string key) => Fields.FirstOrDefault(f => f.Key == key).Value;
}

/// <summary>Four a second: the frame rate, the worst frame, named gauges and every connection's round trip.</summary>
/// <remarks>
/// <see cref="Settings"/>: the current value of each command argument, as <c>command.argument</c>, however it was set
/// (F1 or NetWatchr); NetWatchr's controls follow them.
/// </remarks>
public sealed record Sample(double Seconds, double Fps, double WorstFrameMs, IReadOnlyDictionary<string, double> Gauges,
    IReadOnlyList<ConnectionSample> Connections, IReadOnlyDictionary<string, int>? Settings = null) : TelemetryMessage(Seconds)
{
    public int? Setting(string command, string argument) =>
        Settings is not null && Settings.TryGetValue(command + "." + argument, out int value) ? value : null;

    public double? Gauge(string name) => Gauges.TryGetValue(name, out double value) ? value : null;
}

public sealed record ConnectionSample(int Id, double RoundTripMs);

/// <summary>Unity's warning or error, as the game logged it.</summary>
public sealed record Problem(double Seconds, string Kind, string Text) : TelemetryMessage(Seconds);

/// <summary>The answer to a command NetWatchr sent.</summary>
public sealed record CommandResult(double Seconds, string RequestId, string Name, bool Ran, string Message) : TelemetryMessage(Seconds);

/// <summary>Reads protocol lines. Anything it can't read is null: a newer game's extra types are skipped, not fatal.</summary>
public static class TelemetryParser
{
    public static TelemetryMessage? Parse(string line)
    {
        try
        {
            using JsonDocument document = JsonDocument.Parse(line);
            JsonElement root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
                return null;
            double seconds = Number(root, "t") ?? 0;
            return Text(root, "type") switch
            {
                "hello" => ReadHello(root),
                "event" => new GameEvent(seconds, Text(root, "name") ?? "", ReadFields(root)),
                "request" => new GameEvent(seconds, GameEvent.Asked, ReadRequest(root)),
                "sample" => ReadSample(root, seconds),
                "problem" => new Problem(seconds, Text(root, "kind") ?? "", Text(root, "text") ?? ""),
                "result" => new CommandResult(seconds, Text(root, "requestId") ?? "", Text(root, "name") ?? "",
                    root.TryGetProperty("ran", out JsonElement ran) && ran.ValueKind == JsonValueKind.True, Text(root, "message") ?? ""),
                _ => null,
            };
        }
        catch (JsonException)
        {
            return null;
        }
    }

    /// <summary>The kind of a line, without reading the rest ("event", "sample"...), for recording it.</summary>
    public static string? TypeOf(string line)
    {
        try
        {
            using JsonDocument document = JsonDocument.Parse(line);
            return document.RootElement.ValueKind == JsonValueKind.Object ? Text(document.RootElement, "type") : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static Hello ReadHello(JsonElement root)
    {
        var commands = new List<CommandInfo>();
        if (root.TryGetProperty("commands", out JsonElement list) && list.ValueKind == JsonValueKind.Array)
        {
            foreach (JsonElement command in list.EnumerateArray())
            {
                var arguments = new List<ArgumentInfo>();
                if (command.TryGetProperty("args", out JsonElement args) && args.ValueKind == JsonValueKind.Array)
                {
                    foreach (JsonElement argument in args.EnumerateArray())
                    {
                        arguments.Add(new ArgumentInfo(Text(argument, "name") ?? "", Text(argument, "label") ?? Text(argument, "name") ?? "",
                            (int)(Number(argument, "min") ?? 0), (int)(Number(argument, "max") ?? 0), (int)(Number(argument, "default") ?? 0),
                            Math.Max(1, (int)(Number(argument, "step") ?? 1)), Numbers(argument, "presets"), Texts(argument, "options")));
                    }
                }
                commands.Add(new CommandInfo(Text(command, "name") ?? "", Text(command, "description") ?? "", Text(command, "runsOn") == "here", arguments));
            }
        }
        return new Hello((int)(Number(root, "protocol") ?? 0), Text(root, "product") ?? "", Text(root, "version") ?? "",
            Text(root, "role") ?? "", Text(root, "label"), (int)(Number(root, "pid") ?? 0), Time(root, "startedUtc"),
            Text(root, "logs") ?? "", commands)
        {
            Kit = root.TryGetProperty("kit", out JsonElement kit) && kit.ValueKind == JsonValueKind.Object
                ? new KitInfo(Text(kit, "version") ?? "", Text(kit, "savesTo") ?? "", Texts(kit, "can")) : null,
        };
    }

    private static Sample ReadSample(JsonElement root, double seconds)
    {
        var gauges = new Dictionary<string, double>(StringComparer.Ordinal);
        if (root.TryGetProperty("gauges", out JsonElement map) && map.ValueKind == JsonValueKind.Object)
        {
            foreach (JsonProperty gauge in map.EnumerateObject())
            {
                if (gauge.Value.ValueKind == JsonValueKind.Number)
                    gauges[gauge.Name] = gauge.Value.GetDouble();
            }
        }
        var connections = new List<ConnectionSample>();
        if (root.TryGetProperty("connections", out JsonElement list) && list.ValueKind == JsonValueKind.Array)
        {
            foreach (JsonElement connection in list.EnumerateArray())
                connections.Add(new ConnectionSample((int)(Number(connection, "id") ?? 0), Number(connection, "rttMs") ?? 0));
        }
        var settings = new Dictionary<string, int>(StringComparer.Ordinal);
        if (root.TryGetProperty("settings", out JsonElement values) && values.ValueKind == JsonValueKind.Object)
        {
            foreach (JsonProperty setting in values.EnumerateObject())
            {
                if (setting.Value.ValueKind == JsonValueKind.Number)
                    settings[setting.Name] = (int)setting.Value.GetDouble();
            }
        }
        return new Sample(seconds, Number(root, "fps") ?? 0, Number(root, "worstFrameMs") ?? 0, gauges, connections, settings);
    }

    private static List<KeyValuePair<string, string>> ReadRequest(JsonElement root) =>
        [new("name", Text(root, "name") ?? ""), .. ReadFields(root, "args"), new("ran", root.TryGetProperty("ran", out JsonElement ran) ? FieldText(ran) : "no"), new("message", Text(root, "message") ?? "")];

    private static List<KeyValuePair<string, string>> ReadFields(JsonElement root, string name = "fields")
    {
        var fields = new List<KeyValuePair<string, string>>();
        if (root.TryGetProperty(name, out JsonElement map) && map.ValueKind == JsonValueKind.Object)
        {
            foreach (JsonProperty field in map.EnumerateObject())
                fields.Add(new(field.Name, FieldText(field.Value)));
        }
        return fields;
    }

    private static string FieldText(JsonElement value) => value.ValueKind switch
    {
        JsonValueKind.String => value.GetString() ?? "",
        JsonValueKind.Null => "none",
        JsonValueKind.True => "yes",
        JsonValueKind.False => "no",
        _ => value.GetRawText(),
    };

    private static List<int> Numbers(JsonElement element, string name) =>
        element.TryGetProperty(name, out JsonElement list) && list.ValueKind == JsonValueKind.Array
            ? list.EnumerateArray().Where(e => e.ValueKind == JsonValueKind.Number).Select(e => (int)e.GetDouble()).ToList()
            : [];

    private static List<string> Texts(JsonElement element, string name) =>
        element.TryGetProperty(name, out JsonElement list) && list.ValueKind == JsonValueKind.Array
            ? list.EnumerateArray().Where(e => e.ValueKind == JsonValueKind.String).Select(e => e.GetString() ?? "").ToList()
            : [];

    internal static string? Text(JsonElement element, string name) =>
        element.TryGetProperty(name, out JsonElement value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    internal static double? Number(JsonElement element, string name) =>
        element.TryGetProperty(name, out JsonElement value) && value.ValueKind == JsonValueKind.Number ? value.GetDouble() : null;

    internal static DateTimeOffset Time(JsonElement element, string name) =>
        DateTimeOffset.TryParse(Text(element, name), CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal,
            out DateTimeOffset time) ? time : DateTimeOffset.MinValue;
}

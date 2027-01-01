using System.Globalization;

namespace NetWatchr.Core.Driving;

/// <summary>One thing to do while a game is driven, with its words as they were written.</summary>
/// <param name="OnServer">Whether the game's server does it instead of the player's own process.</param>
public abstract record DriveStep(string Text, bool OnServer);

/// <summary>Lets the game go on for a while.</summary>
public sealed record WaitStep(string Text, bool OnServer, TimeSpan For) : DriveStep(Text, OnServer);

/// <summary>Waits until the game has logged this event, with these values, since the last click, key or command.</summary>
public sealed record EventStep(string Text, bool OnServer, string Name, IReadOnlyList<KeyValuePair<string, string>> Fields, TimeSpan Most) : DriveStep(Text, OnServer);

/// <summary>Takes a picture, with this label on the sheet.</summary>
public sealed record PictureStep(string Text, string Label) : DriveStep(Text, false);

/// <summary>Runs a command from the game's F1 table. Clicks and keys are commands too.</summary>
public sealed record CommandStep(string Text, bool OnServer, string Name, IReadOnlyDictionary<string, int> Values) : DriveStep(Text, OnServer);

/// <summary>A list of steps that can't be read: what is wrong, for the user.</summary>
public sealed class DriveScriptException(string message) : Exception(message);

/// <summary>Reads the list of steps: one to a line, or separated by semicolons. A line that starts with # is a note.</summary>
public static class DriveScript
{
    public const string ClickCommand = "screen.click";
    public const string KeyCommand = "screen.press";

    /// <summary>What a click's place is counted in: a picture is this many parts wide, and as many high.</summary>
    public const int Across = 1000;

    public static readonly TimeSpan EventWait = TimeSpan.FromSeconds(60);

    private static readonly Dictionary<string, int> Buttons = new(StringComparer.Ordinal) { ["left"] = 1, ["right"] = 2, ["middle"] = 3 };

    /// <summary>Keys that have a name instead of a character, by the codes the games' <c>screen.press</c> takes.</summary>
    private static readonly Dictionary<string, int> Keys = new(StringComparer.OrdinalIgnoreCase)
    {
        ["backspace"] = 8, ["tab"] = 9, ["enter"] = 13, ["escape"] = 27, ["space"] = 32, ["f1"] = 1012, ["f2"] = 1013,
        ["pad-a"] = 1000, ["pad-b"] = 1001, ["pad-x"] = 1002, ["pad-y"] = 1003, ["pad-up"] = 1004, ["pad-down"] = 1005, ["pad-left"] = 1006, ["pad-right"] = 1007,
        ["pad-lb"] = 1008, ["pad-rb"] = 1009, ["pad-menu"] = 1010, ["pad-view"] = 1011, ["pad-rs"] = 1014,
    };

    /// <summary>The steps, in order.</summary>
    /// <exception cref="DriveScriptException">A step can't be read.</exception>
    public static IReadOnlyList<DriveStep> Parse(string text)
    {
        List<DriveStep> steps = [];
        foreach (string line in text.Split('\n').Select(each => each.Trim()).Where(each => !each.StartsWith('#')))
        {
            foreach (string step in line.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                steps.AddRange(Read(step));
        }
        return steps.Count > 0 ? steps : throw new DriveScriptException("There are no steps.");
    }

    private static IEnumerable<DriveStep> Read(string step)
    {
        string[] words = step.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        bool onServer = words[0] == "server";
        if (onServer)
            words = words[1..];
        if (words.Length == 0)
            throw Wrong(step, "say what the server should do");
        string[] rest = words[1..];
        if (onServer && words[0] is ("click" or "point" or "key" or "type" or "shot"))
            throw Wrong(step, "a server has no screen, mouse or keyboard");
        return words[0] switch
        {
            "click" => [Click(step, rest)],
            "point" => [rest.Length == 2 ? Pointer(step, rest, 0) : throw Wrong(step, "expected point <across> <down>")],
            "key" => [Key(step, rest)],
            "type" => Typed(step),
            "wait" => [Wait(step, onServer, rest)],
            "shot" => [new PictureStep(step, string.Join(' ', rest))],
            _ => [Command(step, onServer, words[0], rest)],
        };
    }

    private static CommandStep Click(string step, string[] words)
    {
        int button = Buttons["left"];
        if (words.Length is < 2 or > 3 || (words.Length == 3 && !Buttons.TryGetValue(words[2], out button)))
            throw Wrong(step, "expected click <across> <down> [left|right|middle]");
        return Pointer(step, words, button);
    }

    private static CommandStep Pointer(string step, string[] words, int button)
    {
        if (!Whole(words[0], out int x) || !Whole(words[1], out int y) || x is < 0 or > Across || y is < 0 or > Across)
            throw Wrong(step, "the place is two whole numbers from 0 to 1000, in thousandths of the picture's width and height");
        return new CommandStep(step, false, ClickCommand, new Dictionary<string, int> { ["x"] = x, ["y"] = y, ["button"] = button });
    }

    private static CommandStep Key(string step, string[] words)
    {
        int held = 0;
        if (words.Length is < 1 or > 2 || (words.Length == 2 && !Whole(words[1], out held)))
            throw Wrong(step, "expected key <name> [milliseconds held]");
        int code = words[0].Length == 1 ? words[0][0] : Keys.TryGetValue(words[0], out int known) ? known
            : throw Wrong(step, "the key is one character or one of " + string.Join(", ", Keys.Keys));
        return Pressed(step, code, held);
    }

    private static IEnumerable<DriveStep> Typed(string step)
    {
        string text = step["type".Length..].Trim();
        return text.Length > 0 ? text.Select(each => Pressed(step, each, 0)).ToList() : throw Wrong(step, "expected type <text>");
    }

    private static CommandStep Pressed(string step, int code, int held) =>
        new(step, false, KeyCommand, new Dictionary<string, int> { ["code"] = code, ["hold"] = held });

    private static DriveStep Wait(string step, bool onServer, string[] words)
    {
        if (words.Length == 1 && Seconds(words[0]) is { } pause)
            return new WaitStep(step, onServer, pause);
        if (words.Length == 0 || Seconds(words[0]) is not null)
            throw Wrong(step, "expected wait <seconds>, or wait <event> [name=value]... [most seconds]");
        TimeSpan? most = Seconds(words[^1]);
        return new EventStep(step, onServer, words[0], Pairs(step, most is null ? words[1..] : words[1..^1]), most ?? EventWait);
    }

    private static CommandStep Command(string step, bool onServer, string name, string[] words)
    {
        Dictionary<string, int> values = new(StringComparer.Ordinal);
        foreach ((string key, string value) in Pairs(step, words))
            values[key] = Whole(value, out int number) ? number : throw Wrong(step, key + " must be a whole number");
        return new CommandStep(step, onServer, name, values);
    }

    private static List<KeyValuePair<string, string>> Pairs(string step, string[] words) =>
        words.Select(word => word.Split('=', 2)).Select(pair => pair.Length == 2 && pair[0].Length > 0
            ? KeyValuePair.Create(pair[0], pair[1]) : throw Wrong(step, "expected name=value, not \"" + pair[0] + "\"")).ToList();

    private static bool Whole(string text, out int number) => int.TryParse(text, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out number);

    private static TimeSpan? Seconds(string text) =>
        double.TryParse(text, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out double seconds) && seconds < 86400 ? TimeSpan.FromSeconds(seconds) : null;

    private static DriveScriptException Wrong(string step, string why) => new("\"" + step + "\": " + why + ".");
}

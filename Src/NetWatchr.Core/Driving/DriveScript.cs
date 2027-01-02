using System.Globalization;

namespace NetWatchr.Core.Driving;

/// <summary>One thing to do while a game is driven, with its words as they were written.</summary>
/// <param name="OnServer">Whether the game's server does it instead of the player's own process.</param>
public abstract record DriveStep(string Text, bool OnServer)
{
    /// <summary>What <see cref="Player"/> is when all players do it at once.</summary>
    public const int All = -1;

    /// <summary>Which player does it, from 1; 0 when the step doesn't say, as it needn't with one player.</summary>
    public int Player { get; init; }
}

/// <summary>Lets the game go on for a while.</summary>
public sealed record WaitStep(string Text, bool OnServer, TimeSpan For) : DriveStep(Text, OnServer);

/// <summary>Waits until the game has logged this event, with these values, since the last click, key or command.</summary>
public sealed record EventStep(string Text, bool OnServer, string Name, IReadOnlyList<KeyValuePair<string, string>> Fields, TimeSpan Most) : DriveStep(Text, OnServer);

/// <summary>Takes a picture, with this label on the sheet.</summary>
public sealed record PictureStep(string Text, string Label) : DriveStep(Text, false);

/// <summary>Something a player does with a mouse, a keyboard or a gamepad, or sees: the kit inside the game does it.</summary>
/// <param name="Name">The kit's name for it.</param>
public sealed record HandsStep(string Text, string Name, IReadOnlyDictionary<string, string> Values) : DriveStep(Text, false);

/// <summary>Runs a command from the game's F1 table. Its values are numbers or options' names: only the game knows which there are.</summary>
public sealed record CommandStep(string Text, bool OnServer, string Name, IReadOnlyDictionary<string, string> Values) : DriveStep(Text, OnServer);

/// <summary>A list of steps that can't be read: what is wrong, for the user.</summary>
public sealed class DriveScriptException(string message) : Exception(message);

/// <summary>Reads the list of steps: one to a line, or separated by semicolons. A line that starts with # is a note.</summary>
public static class DriveScript
{
    /// <summary>What a click's place is counted in: a picture is this many parts wide, and as many high.</summary>
    public const int Across = 1000;

    public static readonly TimeSpan EventWait = TimeSpan.FromSeconds(60);

    /// <summary>How long words get to appear or to go.</summary>
    public static readonly TimeSpan SeeWait = TimeSpan.FromSeconds(20);

    private static readonly string[] Buttons = ["left", "right", "middle"];

    /// <summary>The steps, in order.</summary>
    /// <exception cref="DriveScriptException">A step can't be read.</exception>
    public static IReadOnlyList<DriveStep> Parse(string text)
    {
        List<DriveStep> steps = [];
        foreach (string line in text.Split('\n').Select(each => each.Trim()).Where(each => !each.StartsWith('#')))
        {
            steps.AddRange(Apart(line).Select(each => each.Trim()).Where(each => each.Length > 0).Select(Read));
        }
        return steps.Count > 0 ? steps : throw new DriveScriptException("There are no steps.");
    }

    /// <summary>The steps on a line: a semicolon between quotes belongs to the words.</summary>
    private static IEnumerable<string> Apart(string line)
    {
        int from = 0;
        bool isQuoted = false;
        for (int i = 0; i < line.Length; i++)
        {
            if (line[i] == '"')
                isQuoted = !isQuoted;
            if (line[i] != ';' || isQuoted)
                continue;
            yield return line[from..i];
            from = i + 1;
        }
        yield return line[from..];
    }

    private static DriveStep Read(string step)
    {
        string[] words = Words(step);
        if (Who(words[0]) is { } player)
        {
            string what = step[words[0].Length..].Trim();
            return what.Length > 0 && Words(what)[0] is { } first && Who(first) is null && first != DriveRules.Server ? Read(what) with { Text = step, Player = player }
                : throw Wrong(step, "expected " + words[0] + " and what to do, such as " + words[0] + " click \"Play\"");
        }
        bool onServer = words[0] == "server";
        if (onServer)
            words = words[1..];
        if (words.Length == 0)
            throw Wrong(step, "say what the server should do");
        string[] rest = words[1..];
        if (onServer && words[0] is ("click" or "point" or "key" or "type" or "pad" or "stick" or "turn" or "press" or "hold" or "let" or "see" or "gone" or "shot"))
            throw Wrong(step, "a server has no screen, mouse or keyboard");
        return words[0] switch
        {
            "click" => Click(step, rest),
            "point" => rest.Length == 2 ? Hands(step, "point", Place(step, rest)) : throw Wrong(step, "expected point <across> <down>"),
            "key" => Held(step, "key", "key", rest),
            "pad" => Held(step, "pad", "button", rest),
            "stick" => Stick(step, rest),
            "turn" => rest.Length == 3 ? Hands(step, "turn", [.. Speed(step, rest), ("ms", Milliseconds(step, rest[2]))]) : throw Wrong(step, "expected turn <across> <down> <milliseconds>"),
            "press" => Press(step, rest),
            "hold" => Hold(step, rest),
            "let" => LetGo(step, rest),
            "type" => Typed(step),
            "see" or "gone" => Seen(step, words[0]),
            "wait" => Wait(step, onServer, rest),
            "shot" => new PictureStep(step, string.Join(' ', rest)),
            _ => Command(step, onServer, words[0], rest),
        };
    }

    /// <summary>The player a step begins with: player1, player2, or all.</summary>
    private static int? Who(string word) => word == "all" ? DriveStep.All
        : word.StartsWith(DriveRules.PlayerPrefix, StringComparison.Ordinal) && int.TryParse(word.AsSpan(DriveRules.PlayerPrefix.Length), NumberStyles.None,
            CultureInfo.InvariantCulture, out int number) && number > 0 ? number : null;

    private static HandsStep Hands(string step, string name, params IEnumerable<(string Key, string Value)> values) =>
        new(step, name, values.ToDictionary(each => each.Key, each => each.Value, StringComparer.Ordinal));

    private static HandsStep Click(string step, string[] words)
    {
        const string expected = "expected click \"<words>\" or click <across> <down>, then left, right or middle";
        if (Quoted(step) is { } quoted)
        {
            string button = quoted.After.Length == 0 ? Buttons[0] : quoted.After;
            return Buttons.Contains(button) ? Hands(step, "click", ("words", quoted.Words), ("button", button)) : throw Wrong(step, expected);
        }
        if (words.Length is < 2 or > 3 || (words.Length == 3 && !Buttons.Contains(words[2])))
            throw Wrong(step, expected);
        return Hands(step, "click", [.. Place(step, words), ("button", words.Length == 3 ? words[2] : Buttons[0])]);
    }

    private static IEnumerable<(string, string)> Place(string step, string[] words)
    {
        if (!Whole(words[0], out int x) || !Whole(words[1], out int y) || x is < 0 or > Across || y is < 0 or > Across)
            throw Wrong(step, "the place is two whole numbers from 0 to 1000, in thousandths of the picture's width and height");
        return [("x", Text(x)), ("y", Text(y))];
    }

    private static HandsStep Held(string step, string name, string what, string[] words)
    {
        if (words.Length is < 1 or > 2)
            throw Wrong(step, "expected " + name + " <name> [milliseconds held]");
        return words.Length == 1 ? Hands(step, name, (what, words[0])) : Hands(step, name, (what, words[0]), ("ms", Milliseconds(step, words[1])));
    }

    private static HandsStep Stick(string step, string[] words)
    {
        if (words.Length != 4 || words[0] is not ("left" or "right") || !Whole(words[1], out int x) || !Whole(words[2], out int y) || Math.Abs(x) > 100 || Math.Abs(y) > 100)
            throw Wrong(step, "expected stick <left|right> <across> <up> <milliseconds>, across and up from -100 to 100");
        return Hands(step, "stick", ("stick", words[0]), ("x", Text(x)), ("y", Text(y)), ("ms", Milliseconds(step, words[3])));
    }

    private static IEnumerable<(string, string)> Speed(string step, string[] words) =>
        Whole(words[0], out int x) && Whole(words[1], out int y) && Math.Abs(x) <= 10000 && Math.Abs(y) <= 10000 ? [("x", Text(x)), ("y", Text(y))]
            : throw Wrong(step, "how fast the mouse moves is two whole numbers from -10000 to 10000, in pixels a second, across and down");

    private static HandsStep Press(string step, string[] words)
    {
        bool isOnPad = words.Length > 1 && words[1] == "pad";
        string[] after = words.Skip(isOnPad ? 2 : 1).ToArray();
        if (words.Length == 0 || after.Length > 1)
            throw Wrong(step, "expected press <action> [pad] [milliseconds held]");
        return Hands(step, "press", [("action", words[0]), ("on", isOnPad ? "pad" : "keys"), ("ms", after.Length == 1 ? Milliseconds(step, after[0]) : "50")]);
    }

    private static HandsStep Hold(string step, string[] words)
    {
        string[] rest = words.Skip(1).ToArray();
        return (words.FirstOrDefault(), rest.Length) switch
        {
            ("key", 1) => Hands(step, "hold", ("what", "key"), ("key", rest[0])),
            ("pad", 1) => Hands(step, "hold", ("what", "pad"), ("button", rest[0])),
            ("mouse", 1) when Buttons.Contains(rest[0]) => Hands(step, "hold", ("what", "mouse"), ("button", rest[0])),
            ("stick", 3) => Hands(step, "hold", [("what", "stick"), .. Stick(step, [.. rest, "0"]).Values.Where(each => each.Key != "ms").Select(each => (each.Key, each.Value))]),
            ("turn", 2) => Hands(step, "hold", [("what", "turn"), .. Speed(step, rest)]),
            ("action", 1) => Hands(step, "hold", ("what", "action"), ("action", rest[0])),
            ("action", 2) when rest[1] == "pad" => Hands(step, "hold", ("what", "action"), ("action", rest[0]), ("on", "pad")),
            _ => throw Wrong(step, "expected hold key <name>, hold pad <name>, hold stick <left|right> <across> <up>, hold mouse <left|right|middle>, hold turn <across> <down>, or hold action <name> [pad]"),
        };
    }

    private static HandsStep LetGo(string step, string[] words)
    {
        if (words.Length is 0 or > 3 || words[0] != "go")
            throw Wrong(step, "expected let go, or let go and what was held, such as let go key w");
        return words.Length == 1 ? Hands(step, "let-go") : Hands(step, "let-go", ("what", string.Join(' ', words[1..])));
    }

    private static HandsStep Typed(string step)
    {
        string text = step["type".Length..].Trim();
        return text.Length > 0 ? Hands(step, "type", ("text", text)) : throw Wrong(step, "expected type <text>");
    }

    private static HandsStep Seen(string step, string name)
    {
        string expected = "expected " + name + " \"<words>\" [most seconds]";
        if (Quoted(step) is not { } quoted)
            throw Wrong(step, expected);
        TimeSpan most = quoted.After.Length == 0 ? SeeWait : Seconds(quoted.After) ?? throw Wrong(step, expected);
        return Hands(step, name, ("words", quoted.Words), ("ms", Text((int)most.TotalMilliseconds)));
    }

    /// <summary>The words between quotes right after the step's name, and what follows them.</summary>
    private static (string Words, string After)? Quoted(string step)
    {
        int open = step.IndexOf('"', StringComparison.Ordinal);
        int close = step.LastIndexOf('"');
        return close > open + 1 && step[..open].Trim() is "click" or "see" or "gone" ? (step[(open + 1)..close], step[(close + 1)..].Trim()) : null;
    }

    private static string Milliseconds(string step, string text) =>
        Whole(text, out int held) && held is >= 0 and <= 60000 ? Text(held) : throw Wrong(step, "the time is in milliseconds, from 0 to 60000");

    private static string Text(int number) => number.ToString(CultureInfo.InvariantCulture);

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
        Dictionary<string, string> values = new(StringComparer.Ordinal);
        foreach ((string key, string value) in Pairs(step, words))
            values[key] = value;
        return new CommandStep(step, onServer, name, values);
    }

    /// <summary>The words of a step; what stands between quotes is one (<c>place="The Old Mill"</c>).</summary>
    private static string[] Words(string step)
    {
        List<string> words = [];
        int from = 0;
        bool isQuoted = false;
        for (int i = 0; i <= step.Length; i++)
        {
            if (i < step.Length && step[i] == '"')
                isQuoted = !isQuoted;
            if (i < step.Length && (step[i] != ' ' || isQuoted))
                continue;
            if (i > from)
                words.Add(step[from..i]);
            from = i + 1;
        }
        return [.. words];
    }

    private static List<KeyValuePair<string, string>> Pairs(string step, string[] words) =>
        words.Select(word => word.Split('=', 2)).Select(pair => pair.Length == 2 && pair[0].Length > 0
            ? KeyValuePair.Create(pair[0], pair[1].Trim('"')) : throw Wrong(step, "expected name=value, not \"" + pair[0] + "\"")).ToList();

    private static bool Whole(string text, out int number) => int.TryParse(text, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out number);

    private static TimeSpan? Seconds(string text) =>
        double.TryParse(text, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out double seconds) && seconds < 86400 ? TimeSpan.FromSeconds(seconds) : null;

    private static DriveScriptException Wrong(string step, string why) => new("\"" + step + "\": " + why + ".");
}

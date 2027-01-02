namespace NetWatchr.Core.Driving;

/// <summary>
/// Clicks and keys through the F1 commands of an Unreal game without the kit. Gone with the kit for Unreal, and before the first release
/// that has <c>drive</c> (Docs/PLAN.md, "Driving a game"): they never move a mouse, so they prove nothing about playing.
/// </summary>
public static class FirstUnrealHands
{
    public const string ClickCommand = "screen.click";
    public const string KeyCommand = "screen.press";
    public const string PictureCommand = "screen.shot";

    private static readonly Dictionary<string, int> Buttons = new(StringComparer.Ordinal) { ["left"] = 1, ["right"] = 2, ["middle"] = 3 };

    /// <summary>The codes <c>screen.press</c> takes for keys that have a name.</summary>
    private static readonly Dictionary<string, int> Keys = new(StringComparer.OrdinalIgnoreCase)
    {
        ["backspace"] = 8, ["tab"] = 9, ["enter"] = 13, ["escape"] = 27, ["space"] = 32, ["f1"] = 1012, ["f2"] = 1013,
    };

    private static readonly Dictionary<string, int> PadButtons = new(StringComparer.OrdinalIgnoreCase)
    {
        ["a"] = 1000, ["b"] = 1001, ["x"] = 1002, ["y"] = 1003, ["up"] = 1004, ["down"] = 1005, ["left"] = 1006, ["right"] = 1007,
        ["lb"] = 1008, ["rb"] = 1009, ["menu"] = 1010, ["view"] = 1011, ["rs"] = 1014,
    };

    /// <summary>The commands that do this step, or null when only the kit can.</summary>
    public static IReadOnlyList<CommandStep>? For(HandsStep step) => step.Name switch
    {
        "click" or "point" when step.Values.ContainsKey("x") => [new CommandStep(step.Text, false, ClickCommand, new Dictionary<string, int>
        {
            ["x"] = Number(step, "x"), ["y"] = Number(step, "y"), ["button"] = step.Name == "point" ? 0 : Buttons[step.Values["button"]],
        })],
        "key" when CodeOf(step.Values["key"]) is { } code => [Press(step, code)],
        "pad" when PadButtons.TryGetValue(step.Values["button"], out int button) => [Press(step, button)],
        "type" => step.Values["text"].Select(each => Press(step, each)).ToList(),
        _ => null,
    };

    private static int? CodeOf(string key) => key.Length == 1 ? key[0] : Keys.TryGetValue(key, out int code) ? code : null;

    private static CommandStep Press(HandsStep step, int code) =>
        new(step.Text, false, KeyCommand, new Dictionary<string, int> { ["code"] = code, ["hold"] = step.Values.ContainsKey("ms") ? Number(step, "ms") : 0 });

    private static int Number(HandsStep step, string name) => int.Parse(step.Values[name], System.Globalization.CultureInfo.InvariantCulture);
}

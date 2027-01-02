using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using UnityEngine;
using UnityEngine.InputSystem.LowLevel;

namespace OddAcre.NetWatchr
{
    /// <summary>What NetWatchr can ask the hands for, by name, with everything as text. The same names in every engine's kit.</summary>
    internal static class KitSteps
    {
        public static readonly IReadOnlyList<string> Names = new[] { "click", "point", "key", "type", "pad", "stick", "see", "gone", "shot", "turn", "press", "hold", "let-go" };

        /// <summary>The step, except a picture, which <see cref="GameKit"/> takes itself.</summary>
        public static IEnumerator Start(Hands hands, string name, IReadOnlyDictionary<string, string> values) => name switch
        {
            "click" when values.ContainsKey("words") => hands.Click(values["words"], Button(values)),
            "click" => hands.Click(Place(values), Button(values)),
            "point" => hands.Point(Place(values)),
            "key" => hands.Key(Text(values, "key"), Seconds(values, 50)),
            "type" => hands.Type(Text(values, "text")),
            "pad" => hands.Pad(Text(values, "button"), Seconds(values, 50)),
            "stick" => hands.Stick(Text(values, "stick") != "right", new Vector2(Number(values, "x", 0) / 100f, Number(values, "y", 0) / 100f), Seconds(values, 500)),
            "turn" => hands.Turn(Turn(values), Seconds(values, 500)),
            "press" => hands.Action(Text(values, "action"), IsOnPad(values), Seconds(values, 50)),
            "hold" => Hold(hands, values),
            "let-go" => hands.LetGo(values.TryGetValue("what", out string? what) ? what : null),
            "see" => Hands.See(Text(values, "words"), Seconds(values, 20000)),
            "gone" => Hands.Gone(Text(values, "words"), Seconds(values, 20000)),
            _ => throw new HandsFailedException("this kit can't do \"" + name + "\""),
        };

        private static IEnumerator Hold(Hands hands, IReadOnlyDictionary<string, string> values) => Text(values, "what") switch
        {
            "key" => hands.HoldKey(Text(values, "key")),
            "pad" => hands.HoldPad(Text(values, "button")),
            "stick" => hands.HoldStick(Text(values, "stick") != "right", new Vector2(Number(values, "x", 0) / 100f, Number(values, "y", 0) / 100f)),
            "mouse" => hands.HoldMouse(Button(values)),
            "turn" => hands.HoldTurn(Turn(values)),
            "action" => hands.HoldAction(Text(values, "action"), IsOnPad(values)),
            string what => throw new HandsFailedException("nobody can hold a \"" + what + "\""),
        };

        /// <summary>In pixels a second, across and down, as places are.</summary>
        private static Vector2 Turn(IReadOnlyDictionary<string, string> values) => new Vector2(Number(values, "x", 0), -Number(values, "y", 0));

        private static bool IsOnPad(IReadOnlyDictionary<string, string> values) => values.TryGetValue("on", out string? on) && on == "pad";

        /// <summary>A place is in thousandths of the picture, from its top left, so that it means the same at every size.</summary>
        private static Vector2 Place(IReadOnlyDictionary<string, string> values) =>
            new Vector2(Mathf.Min(Screen.width * Number(values, "x", 0) / 1000f, Screen.width - 1f), Mathf.Max(Screen.height * (1f - Number(values, "y", 0) / 1000f) - 1f, 0f));

        private static MouseButton Button(IReadOnlyDictionary<string, string> values) => (values.TryGetValue("button", out string? name) ? name : "left") switch
        {
            "left" => MouseButton.Left,
            "right" => MouseButton.Right,
            "middle" => MouseButton.Middle,
            _ => throw new HandsFailedException("a mouse has no button \"" + name + "\""),
        };

        private static string Text(IReadOnlyDictionary<string, string> values, string name) =>
            values.TryGetValue(name, out string? text) ? text : throw new HandsFailedException("the step has no " + name);

        private static float Seconds(IReadOnlyDictionary<string, string> values, int otherwise) => Number(values, "ms", otherwise) / 1000f;

        private static int Number(IReadOnlyDictionary<string, string> values, string name, int otherwise) =>
            !values.TryGetValue(name, out string? text) ? otherwise
            : int.TryParse(text, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out int number) ? number
            : throw new HandsFailedException(name + " must be a whole number");
    }
}

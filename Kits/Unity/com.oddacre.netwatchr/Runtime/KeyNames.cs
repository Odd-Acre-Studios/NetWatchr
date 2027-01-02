using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.Controls;
using UnityEngine.InputSystem.LowLevel;

namespace OddAcre.NetWatchr
{
    /// <summary>What keys and gamepad buttons are called in a step, the same for every engine's kit.</summary>
    public static class KeyNames
    {
        /// <summary>A key that has a name instead of a character, with the code Windows knows it by.</summary>
        private static readonly Dictionary<string, (Key Key, int Code)> Named = new Dictionary<string, (Key, int)>(StringComparer.OrdinalIgnoreCase)
        {
            ["backspace"] = (Key.Backspace, 0x08), ["tab"] = (Key.Tab, 0x09), ["enter"] = (Key.Enter, 0x0D), ["shift"] = (Key.LeftShift, 0x10),
            ["ctrl"] = (Key.LeftCtrl, 0x11), ["alt"] = (Key.LeftAlt, 0x12), ["escape"] = (Key.Escape, 0x1B), ["space"] = (Key.Space, 0x20),
            ["page-up"] = (Key.PageUp, 0x21), ["page-down"] = (Key.PageDown, 0x22), ["end"] = (Key.End, 0x23), ["home"] = (Key.Home, 0x24),
            ["left"] = (Key.LeftArrow, 0x25), ["up"] = (Key.UpArrow, 0x26), ["right"] = (Key.RightArrow, 0x27), ["down"] = (Key.DownArrow, 0x28),
            ["insert"] = (Key.Insert, 0x2D), ["delete"] = (Key.Delete, 0x2E),
            ["f1"] = (Key.F1, 0x70), ["f2"] = (Key.F2, 0x71), ["f3"] = (Key.F3, 0x72), ["f4"] = (Key.F4, 0x73), ["f5"] = (Key.F5, 0x74), ["f6"] = (Key.F6, 0x75),
            ["f7"] = (Key.F7, 0x76), ["f8"] = (Key.F8, 0x77), ["f9"] = (Key.F9, 0x78), ["f10"] = (Key.F10, 0x79), ["f11"] = (Key.F11, 0x7A), ["f12"] = (Key.F12, 0x7B),
        };

        private static readonly Dictionary<string, GamepadButton> Buttons = new Dictionary<string, GamepadButton>(StringComparer.OrdinalIgnoreCase)
        {
            ["a"] = GamepadButton.South, ["b"] = GamepadButton.East, ["x"] = GamepadButton.West, ["y"] = GamepadButton.North,
            ["up"] = GamepadButton.DpadUp, ["down"] = GamepadButton.DpadDown, ["left"] = GamepadButton.DpadLeft, ["right"] = GamepadButton.DpadRight,
            ["lb"] = GamepadButton.LeftShoulder, ["rb"] = GamepadButton.RightShoulder, ["ls"] = GamepadButton.LeftStick, ["rs"] = GamepadButton.RightStick,
            ["lt"] = GamepadButton.LeftTrigger, ["rt"] = GamepadButton.RightTrigger,
            ["menu"] = GamepadButton.Start, ["view"] = GamepadButton.Select,
        };

        /// <summary>The keys in <c>w</c>, <c>escape</c> or <c>shift+w</c>, by what this keyboard has printed on them.</summary>
        public static IReadOnlyList<(Key Key, int Code)> Keys(string names, Keyboard keyboard) =>
            (names == "+" ? new[] { names } : names.Split('+')).Select(name => One(name, keyboard)).ToList();

        /// <summary>The code Windows knows a key by, or 0 when only the device needs to hear of it.</summary>
        internal static int Code(Key key) => key is >= Key.A and <= Key.Z ? 'A' + (key - Key.A) : key == Key.Digit0 ? '0' : key is >= Key.Digit1 and <= Key.Digit9 ? '1' + (key - Key.Digit1)
            : Named.Values.Where(each => each.Key == key).Select(each => each.Code).FirstOrDefault();

        public static GamepadButton Button(string name) =>
            Buttons.TryGetValue(name, out GamepadButton button) ? button : throw new HandsFailedException("a gamepad has no button \"" + name + "\"; it has " + string.Join(", ", Buttons.Keys));

        private static (Key, int) One(string name, Keyboard keyboard)
        {
            if (Named.TryGetValue(name, out (Key, int) named))
            {
                return named;
            }
            if (name.Length == 1)
            {
                char letter = char.ToUpperInvariant(name[0]);
                if (letter is >= 'A' and <= 'Z')
                {
                    return (Key.A + (letter - 'A'), letter);
                }
                if (letter is >= '0' and <= '9')
                {
                    return (letter == '0' ? Key.Digit0 : Key.Digit1 + (letter - '1'), letter);
                }
                if (keyboard.FindKeyOnCurrentKeyboardLayout(name) is KeyControl found)
                {
                    return (found.keyCode, 0);
                }
            }
            throw new HandsFailedException("no key is called \"" + name + "\"; a key is one character or one of " + string.Join(", ", Named.Keys));
        }
    }
}

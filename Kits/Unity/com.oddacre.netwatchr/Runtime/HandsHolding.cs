using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.Controls;
using UnityEngine.InputSystem.LowLevel;

namespace OddAcre.NetWatchr
{
    /// <summary>What the hands hold on to while they do other things, the mouse that turns a camera, and actions by the game's own names.</summary>
    public sealed partial class Hands
    {
        private readonly Dictionary<string, Action> _holding = new Dictionary<string, Action>(StringComparer.OrdinalIgnoreCase);
        private Vector2 _turning;
        private double _turnedAt;

        /// <summary>Keeps a key down, or several (<c>shift+w</c>), until <see cref="LetGo"/>.</summary>
        public IEnumerator HoldKey(string names) => Hold("key " + names, KeyGrip(names));

        /// <summary>Keeps a gamepad's button down or a trigger pulled, until <see cref="LetGo"/>.</summary>
        public IEnumerator HoldPad(string name) => Hold("pad " + name, PadGrip(KeyNames.Button(name)));

        /// <summary>Keeps a stick tilted (from -1 to 1 each way, up is positive), until <see cref="LetGo"/> or another tilt.</summary>
        public IEnumerator HoldStick(bool left, Vector2 tilt)
        {
            string what = left ? "stick left" : "stick right";
            _holding.Remove(what);
            return Hold(what, isDown => Tilt(left, isDown ? tilt : Vector2.zero));
        }

        /// <summary>Keeps a mouse button down, until <see cref="LetGo"/>. Moving the mouse meanwhile drags.</summary>
        public IEnumerator HoldMouse(MouseButton button) => Hold("mouse " + button, MouseGrip(button));

        /// <summary>Keeps the mouse moving at so many pixels a second (up is positive), as somebody does who looks around, until <see cref="LetGo"/> or another turn.</summary>
        public IEnumerator HoldTurn(Vector2 speed)
        {
            _holding.Remove("turn");
            return Hold("turn", isDown => Turning(isDown ? speed : Vector2.zero));
        }

        /// <summary>Keeps an action of the game's pressed, on whatever it is set to now, until <see cref="LetGo"/>.</summary>
        public IEnumerator HoldAction(string name, bool onPad = false) => Hold("action " + name, ActionGrip(name, onPad));

        /// <summary>Moves the mouse at so many pixels a second for so long, without a place to go to: for a game that keeps the pointer.</summary>
        public IEnumerator Turn(Vector2 speed, float seconds)
        {
            Turning(speed);
            yield return Hold(seconds);
            Turning(Vector2.zero);
            yield return Hold(Moment);
        }

        /// <summary>Presses an action by the name it has in the game, on whatever it is set to now, for so long.</summary>
        /// <param name="name">The action's name, or <c>move:up</c> for one direction of an action that has several.</param>
        /// <param name="onPad">Whether to press it on the gamepad instead of on the keyboard or mouse.</param>
        public IEnumerator Action(string name, bool onPad = false, float seconds = Moment)
        {
            Action<bool> grip = ActionGrip(name, onPad);
            grip(true);
            yield return Hold(seconds);
            grip(false);
            yield return Hold(Moment);
        }

        /// <summary>Lets go of one thing (<c>key w</c>, <c>stick left</c>, <c>turn</c>), or of everything.</summary>
        public IEnumerator LetGo(string? what = null)
        {
            if (what != null && !_holding.ContainsKey(what))
            {
                throw new HandsFailedException("\"" + what + "\" isn't held" + (_holding.Count > 0 ? "; held now: " + string.Join(", ", _holding.Keys) : ", and nothing else is"));
            }
            foreach (string each in what != null ? new[] { what } : _holding.Keys.ToArray())
            {
                _holding[each]();
                _holding.Remove(each);
            }
            yield return Hold(Moment);
        }

        private IEnumerator Hold(string what, Action<bool> grip)
        {
            if (_holding.ContainsKey(what))
            {
                throw new HandsFailedException("\"" + what + "\" is held already");
            }
            grip(true);
            _holding[what] = () => grip(false);
            yield return Hold(Moment);
        }

        private Action<bool> KeyGrip(string names)
        {
            IReadOnlyList<(Key Key, int Code)> keys = KeyNames.Keys(names, Keyboard);
            return isDown => Fingers(keys, isDown);
        }

        private void Fingers(IReadOnlyList<(Key Key, int Code)> keys, bool areDown)
        {
            foreach ((Key key, int code) in keys)
            {
                if (areDown && !_keys.Add(key))
                {
                    throw new HandsFailedException("the key " + key + " is held already");
                }
                if (!areDown)
                {
                    _keys.Remove(key);
                }
                OwnWindow.Press(code, areDown);
            }
            InputSystem.QueueStateEvent(Keyboard, new KeyboardState(_keys.ToArray()));
        }

        private Action<bool> PadGrip(GamepadButton button) => isDown => Squeeze(button, isDown);

        private Action<bool> MouseGrip(MouseButton button)
        {
            _ = Mouse;
            return isDown => Button(button, isDown);
        }

        private void Turning(Vector2 speed)
        {
            _ = Mouse;
            InputSystem.onBeforeUpdate -= TurnOn;
            _turning = speed;
            _turnedAt = Time.realtimeSinceStartupAsDouble;
            if (speed != Vector2.zero)
            {
                InputSystem.onBeforeUpdate += TurnOn;
            }
        }

        private void TurnOn()
        {
            double now = Time.realtimeSinceStartupAsDouble;
            InputSystem.QueueStateEvent(Mouse, Mice(_turning * (float)(now - _turnedAt)));
            _turnedAt = now;
        }

        /// <summary>The control that an action is on now, and how to press it on the device itself.</summary>
        private Action<bool> ActionGrip(string name, bool onPad)
        {
            string[] parts = name.Split(':');
            List<InputAction> named = InputSystem.ListEnabledActions().Where(each => string.Equals(each.name, parts[0], StringComparison.OrdinalIgnoreCase)).ToList();
            if (named.Count == 0)
            {
                throw new HandsFailedException("the game listens to no action \"" + parts[0] + "\" now; it listens to "
                    + string.Join(", ", InputSystem.ListEnabledActions().Select(each => each.name).Distinct().OrderBy(each => each, StringComparer.Ordinal)));
            }
            if (onPad)
            {
                // Its controls are only known once there is a gamepad.
                Feel();
            }
            foreach (InputAction action in named)
            {
                foreach (InputBinding binding in action.bindings.Where(each => parts.Length == 1 ? !each.isComposite && !each.isPartOfComposite
                    : each.isPartOfComposite && string.Equals(each.name, parts[1], StringComparison.OrdinalIgnoreCase)))
                {
                    InputDevice?[] devices = onPad ? new InputDevice?[] { _pad } : new InputDevice?[] { _keyboard, _mouse };
                    foreach (InputDevice device in devices.OfType<InputDevice>())
                    {
                        if (!string.IsNullOrEmpty(binding.effectivePath) && InputControlPath.TryFindControl(device, binding.effectivePath) is { } control && Grip(control) is { } grip)
                        {
                            return grip;
                        }
                    }
                }
            }
            string[] ways = named.SelectMany(each => each.bindings).Where(each => each.isPartOfComposite).Select(each => parts[0] + ":" + each.name).Distinct().ToArray();
            throw new HandsFailedException("the action \"" + name + "\" is on nothing that can be pressed on the " + (onPad ? "gamepad" : "keyboard or mouse")
                + (parts.Length == 1 && ways.Length > 0 ? "; it has " + string.Join(", ", ways) : string.Empty));
        }

        private Action<bool>? Grip(InputControl control)
        {
            switch (control)
            {
                case KeyControl key:
                    return isDown => Fingers(new[] { (key.keyCode, KeyNames.Code(key.keyCode)) }, isDown);
                case ButtonControl side when side.parent is StickControl stick:
                    Vector2 tilt = side == stick.up ? Vector2.up : side == stick.down ? Vector2.down : side == stick.left ? Vector2.left : Vector2.right;
                    return isDown => Tilt(stick == _pad!.leftStick, isDown ? tilt : Vector2.zero);
                case ButtonControl button when button.device is Gamepad pad:
                    GamepadButton? found = Enum.GetValues(typeof(GamepadButton)).Cast<GamepadButton>().Where(each => pad[each] == button).Select(each => (GamepadButton?)each).FirstOrDefault();
                    return found is { } known ? PadGrip(known) : null;
                case ButtonControl button when button.device is Mouse mouse:
                    return button == mouse.leftButton ? MouseGrip(MouseButton.Left) : button == mouse.rightButton ? MouseGrip(MouseButton.Right)
                        : button == mouse.middleButton ? MouseGrip(MouseButton.Middle) : button == mouse.forwardButton ? MouseGrip(MouseButton.Forward)
                        : button == mouse.backButton ? MouseGrip(MouseButton.Back) : null;
                default:
                    return null;
            }
        }
    }
}

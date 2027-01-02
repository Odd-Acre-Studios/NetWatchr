using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using UnityEngine.InputSystem.UI;

namespace OddAcre.NetWatchr
{
    /// <summary>
    /// A player's hands: they move a mouse, press its buttons and the keys, and hold a gamepad. Everything they do is an event on the
    /// device itself, so it goes through the game's bindings, its event system and whatever lies in the way, and fails when it
    /// would for a player. For NetWatchr's steps in a built game, and for a game's own play tests: <c>yield return hands.Click("Play")</c>.
    /// </summary>
    /// <remarks>
    /// Nobody has clicked on a window nobody can see, so the game is told not to mind: what a game does when it loses the focus
    /// can't be tested with these.
    /// </remarks>
    public sealed partial class Hands : IDisposable
    {
        private const float Moment = 0.05f;
        private const int MovesPerWay = 8;

        /// <summary>How long a control gets to appear, or to come out from under another, before a click on it fails.</summary>
        public const float Patience = 5f;

        private readonly InputSettings.BackgroundBehavior _behaviorBefore;
        private readonly bool _runBefore;
        private readonly List<InputDevice> _added = new List<InputDevice>();
        private readonly HashSet<Key> _keys = new HashSet<Key>();
        private EventSystem? _listener;
        private readonly Mouse? _mouse;
        private readonly Keyboard? _keyboard;
        private Gamepad? _pad;
        private GamepadState _held;
        private readonly HashSet<MouseButton> _buttons = new HashSet<MouseButton>();
        private Vector2 _at;
#if UNITY_EDITOR
        private readonly InputSettings.EditorInputBehaviorInPlayMode _editorBefore;
#endif

        public Hands()
        {
            _runBefore = Application.runInBackground;
            _behaviorBefore = InputSystem.settings.backgroundBehavior;
            Application.runInBackground = true;
            InputSystem.settings.backgroundBehavior = InputSettings.BackgroundBehavior.IgnoreFocus;
#if UNITY_EDITOR
            _editorBefore = InputSystem.settings.editorInputBehaviorInPlayMode;
            InputSystem.settings.editorInputBehaviorInPlayMode = InputSettings.EditorInputBehaviorInPlayMode.AllDeviceInputAlwaysGoesToGameView;
#endif
            _mouse = Device<Mouse>();
            _keyboard = Device<Keyboard>();
            _at = _mouse?.position.ReadValue() ?? Vector2.zero;
        }

        /// <summary>
        /// A built game with a window has to have got its devices from Windows: one that hasn't can't be played by anybody, so it
        /// gets none here either. Without a window, and in the editor, where a real mouse may be lying, it gets its own.
        /// </summary>
        private T? Device<T>() where T : InputDevice
        {
            T? device = InputSystem.devices.OfType<T>().FirstOrDefault(each => each.native);
            if (Application.isEditor || Application.isBatchMode)
            {
                device = InputSystem.AddDevice<T>();
                _added.Add(device);
            }
            if (device != null)
            {
                InputSystem.EnableDevice(device);
                device.MakeCurrent();
            }
            return device;
        }

        private Mouse Mouse => _mouse ?? throw new HandsFailedException("the game has no mouse from Windows, so nobody could click in it");

        private Keyboard Keyboard => _keyboard ?? throw new HandsFailedException("the game has no keyboard from Windows, so nobody could press a key in it");

        public void Dispose()
        {
            InputSystem.onBeforeUpdate -= TurnOn;
            foreach (InputDevice device in _added)
            {
                InputSystem.RemoveDevice(device);
            }
            _added.Clear();
            if (_listener != null)
            {
                UnityEngine.Object.Destroy(_listener.gameObject);
            }
            InputSystem.settings.backgroundBehavior = _behaviorBefore;
            Application.runInBackground = _runBefore;
#if UNITY_EDITOR
            InputSystem.settings.editorInputBehaviorInPlayMode = _editorBefore;
#endif
        }

        /// <summary>Waits until these words can be seen.</summary>
        public static IEnumerator See(string words, float seconds = 20f)
        {
            float end = Time.realtimeSinceStartup + seconds;
            while (Words.Find(words).Count == 0)
            {
                if (Time.realtimeSinceStartup >= end)
                {
                    throw new HandsFailedException("nothing on the screen says \"" + words + "\"");
                }
                yield return null;
            }
        }

        /// <summary>Waits until these words are nowhere on the screen.</summary>
        public static IEnumerator Gone(string words, float seconds = 20f)
        {
            float end = Time.realtimeSinceStartup + seconds;
            while (Words.Find(words).Count > 0)
            {
                if (Time.realtimeSinceStartup >= end)
                {
                    throw new HandsFailedException("the screen still says \"" + words + "\"");
                }
                yield return null;
            }
        }

        /// <summary>Told when the mouse is on the words and about to press: what changes from here on, the click did.</summary>
        internal Action? Pressing { get; set; }

        /// <summary>Clicks on these words, once they can be seen and a click would reach them.</summary>
        public IEnumerator Click(string words, MouseButton button = MouseButton.Left)
        {
            float end = Time.realtimeSinceStartup + Patience;
            while (true)
            {
                string? wrong = Reach(words, out Vector2 at);
                if (wrong == null && Vector2.Distance(at, _at) < 1f)
                {
                    break;
                }
                if (wrong == null)
                {
                    // Looked for again once the mouse is there: a menu may still be sliding in, or may open something under the mouse.
                    yield return Point(at);
                }
                if (Time.realtimeSinceStartup >= end)
                {
                    throw new HandsFailedException(wrong ?? "\"" + words + "\" doesn't hold still");
                }
                yield return null;
            }
            Pressing?.Invoke();
            yield return Press(button);
        }

        /// <summary>Clicks at a place on the screen, in pixels from the bottom left.</summary>
        public IEnumerator Click(Vector2 at, MouseButton button = MouseButton.Left)
        {
            yield return Point(at);
            yield return Press(button);
        }

        /// <summary>Moves the mouse to a place on the screen, over some frames, as a hand does.</summary>
        public IEnumerator Point(Vector2 to)
        {
            if (Application.isEditor)
            {
                Listen();
            }
            Vector2 from = _at;
            for (int i = 1; i <= MovesPerWay; i++)
            {
                Vector2 next = Vector2.Lerp(from, to, i / (float)MovesPerWay);
                Vector2 way = next - _at;
                _at = next;
                InputSystem.QueueStateEvent(Mouse, Mice(way));
                yield return null;
            }
            yield return Hold(Moment);
        }

        /// <summary>
        /// UI Toolkit without an event system in the scene hears no mouse in an editor nobody looks at, though it does in a built
        /// game. So the editor gets one while the scene has none. Words on a canvas still fail then: they'd be dead in a built game.
        /// </summary>
        private void Listen()
        {
            EventSystem? theirs = UnityEngine.Object.FindObjectsByType<EventSystem>(FindObjectsInactive.Exclude).FirstOrDefault(each => each != _listener);
            if (_listener != null && theirs != null)
            {
                UnityEngine.Object.DestroyImmediate(_listener.gameObject);
            }
            if (_listener == null && theirs == null && UnityEngine.Object.FindAnyObjectByType<UnityEngine.UIElements.UIDocument>() != null)
            {
                _listener = new GameObject(ListenerName, typeof(EventSystem), typeof(InputSystemUIInputModule)).GetComponent<EventSystem>();
            }
        }

        internal const string ListenerName = "NetWatchr event system";

        /// <summary>Presses a key, or several at once (<c>shift+w</c>), holds them for so long, and lets go.</summary>
        public IEnumerator Key(string names, float seconds = Moment)
        {
            Action<bool> grip = KeyGrip(names);
            grip(true);
            yield return Hold(seconds);
            grip(false);
            yield return Hold(Moment);
        }

        /// <summary>
        /// Writes into whatever has the focus. Only in a built game with a window: Unity's text fields read what Windows sends there.
        /// </summary>
        public IEnumerator Type(string text)
        {
            if (!OwnWindow.IsThere)
            {
                throw new HandsFailedException("typing needs a built game with a window");
            }
            _ = Keyboard;
            if (!Words.IsWriting())
            {
                throw new HandsFailedException("no text field has the focus, so the letters would go nowhere: click on one first");
            }
            foreach (char letter in text)
            {
                OwnWindow.Write(letter);
                yield return Hold(0.02f);
            }
            yield return Hold(Moment);
        }

        /// <summary>Presses a button or a trigger of a gamepad all the way, holds it for so long, and lets go.</summary>
        public IEnumerator Pad(string name, float seconds = Moment)
        {
            GamepadButton button = KeyNames.Button(name);
            Squeeze(button, true);
            yield return Hold(seconds);
            Squeeze(button, false);
            yield return Hold(Moment);
        }

        /// <summary>A trigger is no button to the device: it says how far it is pulled.</summary>
        private void Squeeze(GamepadButton button, bool isDown)
        {
            switch (button)
            {
                case GamepadButton.LeftTrigger:
                    _held.leftTrigger = isDown ? 1f : 0f;
                    break;
                case GamepadButton.RightTrigger:
                    _held.rightTrigger = isDown ? 1f : 0f;
                    break;
                default:
                    _held = _held.WithButton(button, isDown);
                    break;
            }
            Feel();
        }

        /// <summary>Tilts a stick for so long (from -1 to 1 each way, up is positive), and lets it go back.</summary>
        public IEnumerator Stick(bool left, Vector2 tilt, float seconds)
        {
            Tilt(left, tilt);
            yield return Hold(seconds);
            Tilt(left, Vector2.zero);
            yield return Hold(Moment);
        }

        private void Tilt(bool left, Vector2 tilt)
        {
            if (left)
            {
                _held.leftStick = tilt;
            }
            else
            {
                _held.rightStick = tilt;
            }
            Feel();
        }

        private void Feel()
        {
            if (_pad == null)
            {
                _pad = InputSystem.AddDevice<Gamepad>();
                _added.Add(_pad);
            }
            InputSystem.QueueStateEvent(_pad, _held);
        }

        private IEnumerator Press(MouseButton button)
        {
            Button(button, true);
            yield return Hold(Moment);
            Button(button, false);
            yield return Hold(Moment);
        }

        private void Button(MouseButton button, bool isDown)
        {
            if (isDown && !_buttons.Add(button))
            {
                throw new HandsFailedException("the mouse's " + button + " button is held already");
            }
            if (!isDown)
            {
                _buttons.Remove(button);
            }
            InputSystem.QueueStateEvent(Mouse, Mice(Vector2.zero));
        }

        /// <summary>The mouse where it is, with the buttons that are down, moving this way.</summary>
        private MouseState Mice(Vector2 way)
        {
            MouseState state = new MouseState { position = _at, delta = way };
            foreach (MouseButton button in _buttons)
            {
                state = state.WithButton(button);
            }
            return state;
        }

        private static string? Reach(string words, out Vector2 at)
        {
            at = Vector2.zero;
            List<Words> found = Words.Find(words);
            if (found.Count == 0)
            {
                return "nothing on the screen says \"" + words + "\"";
            }
            // A heading may say the same as a button. The button is meant, and when it can't be clicked, the heading is no way around that.
            List<Words> controls = found.Where(each => each.IsControl).ToList();
            found = controls.Count > 0 ? controls : found;
            List<Words> free = found.Where(each => each.InTheWay() == null).ToList();
            if (free.Count == 0)
            {
                return "\"" + words + "\" can't be clicked: " + found[0].InTheWay();
            }
            if (free.Count > 1)
            {
                return free.Count + " things that can be clicked say \"" + words + "\"; click a place instead";
            }
            at = free[0].Middle;
            return null;
        }

        /// <summary>At least two frames, so that the game has seen it.</summary>
        private static IEnumerator Hold(float seconds)
        {
            float end = Time.realtimeSinceStartup + seconds;
            yield return null;
            yield return null;
            while (Time.realtimeSinceStartup < end)
            {
                yield return null;
            }
        }
    }
}

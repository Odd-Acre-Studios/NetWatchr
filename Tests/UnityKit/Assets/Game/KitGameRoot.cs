using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;
using UnityEngine.InputSystem;

namespace OddAcre.KitGame
{
    /// <summary>
    /// The smallest game that has what real ones have: a title, a name to type, a place to walk in, a save, and the same screens in
    /// both of Unity's interfaces. It shows on the screen what reached it, so a picture or a step can tell.
    /// </summary>
    public sealed class KitGameRoot : MonoBehaviour
    {
        private readonly List<IScreens> _screens = new List<IScreens>();
        private IScreens _shown = null!;
        private string _saves = string.Empty;
        private float _walked;
        private int _jumps;
        private bool _isSqueezed;
        private float _turned;
        private int _waves;
        private readonly InputAction _wave = new InputAction("wave", InputActionType.Button, "<Keyboard>/g");
        private readonly InputAction _move = new InputAction("move", InputActionType.Value);
        private bool _playing;
#if UNITY_EDITOR || DEVELOPMENT_BUILD
        private static readonly string[] s_places = { "Title", "Name", "The Old Mill" };
        private NetWatchr.GameKit? _kit;
#endif

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Begin() => new GameObject("Game").AddComponent<KitGameRoot>();

        private void Awake()
        {
            double awoke = Time.realtimeSinceStartupAsDouble;
            string[] given = Environment.GetCommandLineArgs();
            int at = Array.IndexOf(given, "-saveFolder");
            _saves = at >= 0 && at + 1 < given.Length ? given[at + 1] : Application.persistentDataPath;
            _wave.AddBinding("<Gamepad>/buttonNorth");
            _move.AddCompositeBinding("2DVector").With("up", "<Keyboard>/t").With("down", "<Keyboard>/v").With("left", "<Keyboard>/f").With("right", "<Keyboard>/h");
            // As a game does whose player changed a key.
            if (Array.IndexOf(given, "-waveOnMouse") >= 0)
            {
                _wave.ApplyBindingOverride(0, "<Mouse>/rightButton");
            }
            _wave.Enable();
            _move.Enable();
            AudioListener.volume = 1f;
            AudioSource hum = gameObject.AddComponent<AudioSource>();
            hum.clip = AudioClip.Create("hum", 44100, 1, 44100, false);
            hum.loop = true;
            hum.ignoreListenerVolume = true;
            hum.Play();
#if UNITY_EDITOR || DEVELOPMENT_BUILD
            _kit = NetWatchr.GameKit.Start(new NetWatchr.KitGame("local", _saves, new[]
            {
                new NetWatchr.TelemetryCommand("sound.check", "Refuses when this game could be heard", NetWatchr.TelemetryCommandPlace.Here),
                new NetWatchr.TelemetryCommand("place.go", "Goes to a place", NetWatchr.TelemetryCommandPlace.Here,
                    new[] { new NetWatchr.TelemetryArgument("place", "Place", 0, s_places.Length - 1, 0, Options: s_places) }),
            }, (name, values) => name == "place.go" ? Go(values["place"]) : Heard()));
            _kit?.EventAt(awoke, "game.awoke");
#endif
            // A game with only UI Toolkit has no uGUI event system, and then Unity hears the mouse another way.
            if (Array.IndexOf(given, "-panelOnly") < 0)
            {
                _screens.Add(gameObject.AddComponent<CanvasScreens>());
            }
            _screens.Add(gameObject.AddComponent<PanelScreens>());
            foreach (IScreens each in _screens)
            {
                each.Chosen += Choose;
                each.Named += Play;
                each.Hide();
            }
            Show(_screens[0]);
        }

        private void Show(IScreens screens)
        {
            _shown?.Hide();
            _shown = screens;
            _playing = false;
            _shown.Title(File.Exists(SaveFile) ? "Welcome back, " + File.ReadAllText(SaveFile) : "No save yet");
            Say("screen.opened", ("screen", "title"), ("interface", screens.GetType().Name));
        }

        private void Choose(string what)
        {
            if (what == "Nothing")
            {
                return;
            }
            Say("button.pressed", ("button", what));
            switch (what)
            {
                case "Fade":
                    _shown.Fade(2f);
                    break;
                case "New game":
                    _shown.AskName();
                    Say("screen.opened", ("screen", "name"), ("interface", _shown.GetType().Name));
                    break;
                case "Other interface":
                    Show(_screens[(_screens.IndexOf(_shown) + 1) % _screens.Count]);
                    break;
                default:
                    _shown.Note("You pressed " + what);
                    break;
            }
        }

        private void Play(string name)
        {
            Directory.CreateDirectory(_saves);
            File.WriteAllText(SaveFile, name);
            AudioListener.volume = 1f;
            _walked = 0f;
            _jumps = 0;
            _turned = 0f;
            _waves = 0;
            _playing = true;
            _shown.World(Contracts.Greeting.To(name));
            Say("game.started", ("name", name));
        }

        private string SaveFile => Path.Combine(_saves, "name.txt");

        private void Update()
        {
            Keyboard? keyboard = Keyboard.current;
            Gamepad? pad = Gamepad.current;
            if (keyboard != null && keyboard.escapeKey.wasPressedThisFrame && _playing)
            {
                Show(_shown);
            }
            if (!_playing)
            {
                return;
            }
            float ahead = (keyboard != null && keyboard.wKey.isPressed ? 1f : 0f) + (pad?.leftStick.ReadValue().y ?? 0f) + _move.ReadValue<Vector2>().y;
            _turned += Mouse.current?.delta.ReadValue().x ?? 0f;
            _waves += _wave.WasPressedThisFrame() ? 1 : 0;
            _walked += ahead * Time.deltaTime * (keyboard != null && keyboard.leftShiftKey.isPressed ? 2f : 1f);
            if ((keyboard != null && keyboard.spaceKey.wasPressedThisFrame) || (pad != null && pad.buttonSouth.wasPressedThisFrame))
            {
                _jumps++;
                Say("player.jumped", ("times", _jumps));
            }
            float squeeze = pad?.rightTrigger.ReadValue() ?? 0f;
            if (squeeze > 0.9f != _isSqueezed)
            {
                _isSqueezed = !_isSqueezed;
                Say("trigger.squeezed", ("now", _isSqueezed));
            }
            _shown.Note(FormattableString.Invariant($"Walked {_walked:0.0} m, jumped {_jumps}, turned {_turned:0}, waved {_waves}"));
            if (_turned > 1000f)
            {
                _turned = 0f;
                Say("player.turnedAround");
            }
        }

#if UNITY_EDITOR || DEVELOPMENT_BUILD
        private NetWatchr.TelemetryCommandOutcome Go(int place)
        {
            switch (place)
            {
                case 0:
                    Show(_shown);
                    break;
                case 1:
                    Choose("New game");
                    break;
                default:
                    Play(s_places[place]);
                    break;
            }
            return NetWatchr.TelemetryCommandOutcome.Done;
        }

        /// <summary>The game tries to be loud, as a real one does without meaning to: full volume, and a sound that doesn't mind the volume.</summary>
        private NetWatchr.TelemetryCommandOutcome Heard() =>
            AudioListener.volume > 0f || !GetComponent<AudioSource>().mute ? NetWatchr.TelemetryCommandOutcome.Refused("this game can be heard") : NetWatchr.TelemetryCommandOutcome.Done;
#endif

        private void Say(string name, params (string Key, object? Value)[] fields)
        {
            Debug.Log("[play] " + name);
#if UNITY_EDITOR || DEVELOPMENT_BUILD
            if (_kit != null)
            {
                _kit.Event(name, fields);
            }
#endif
        }
    }

    /// <summary>The game's screens in one of Unity's interfaces.</summary>
    public interface IScreens
    {
        event Action<string> Chosen;

        event Action<string> Named;

        void Title(string save);

        void AskName();

        void World(string greeting);

        void Note(string text);

        /// <summary>Covers everything in black that lets the mouse through, for so long.</summary>
        void Fade(float seconds);

        void Hide();
    }
}

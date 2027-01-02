using System.Collections;
using System.Collections.Generic;
using NUnit.Framework;
using OddAcre.NetWatchr;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.TestTools;
using UnityEngine.UIElements;

namespace OddAcre.KitGame.PlayTests
{
    /// <summary>The same hands in a game's own play tests, in the editor and without a window.</summary>
    public sealed class HandsTests
    {
        private Hands _hands = null!;
        private GameObject _game = null!;
        private IScreens _screens = null!;

        [SetUp]
        public void Begin()
        {
            foreach (KitGameRoot running in Object.FindObjectsByType<KitGameRoot>(FindObjectsInactive.Include))
            {
                Object.Destroy(running.gameObject);
            }
            _hands = new Hands();
        }

        [TearDown]
        public void End()
        {
            _hands.Dispose();
            Object.Destroy(_game);
        }

        private IEnumerator Open(string interfaceName)
        {
            yield return null;
            _game = new GameObject("Screens", typeof(AudioListener));
            IScreens screens = _screens = interfaceName == "canvas" ? _game.AddComponent<CanvasScreens>() : (IScreens)_game.AddComponent<PanelScreens>();
            screens.Chosen += what => screens.Note("You pressed " + what);
            screens.Title("No save yet");
            yield return Hands.See("Kit Game, " + interfaceName, 2f);
        }

        [UnityTest]
        public IEnumerator AClickOnWordsPressesTheButton([Values("canvas", "panel")] string interfaceName)
        {
            yield return Open(interfaceName);
            yield return _hands.Click("Options");
            yield return Hands.See("You pressed Options", 2f);
        }

        /// <summary><b>What breaks if this fails:</b> a test passes on a button no player could press.</summary>
        [UnityTest]
        public IEnumerator WhatAPlayerCouldntPressFails([Values("canvas", "panel")] string interfaceName, [Values("Credits", "Covered")] string words)
        {
            yield return Open(interfaceName);
            string? why = null;
            yield return Failing(_hands.Click(words), message => why = message);
            Assert.That(why, Does.Contain(words == "Credits" ? "it is disabled" : "it is covered by \"Fog\""));
        }

        /// <summary><b>What breaks if this fails:</b> a test says it pressed something, and pressed a heading.</summary>
        [UnityTest]
        public IEnumerator AHeadingOnAScreenThatTakesTheMouseIsNoButton()
        {
            yield return Open("panel");
            string? why = null;
            yield return Failing(_hands.Click("Kit Game, panel"), message => why = message);
            Assert.That(why, Does.Contain("nothing there takes a click"));
        }

        /// <summary><b>What breaks if this fails:</b> a game's own kind of button can't be clicked by its words.</summary>
        [UnityTest]
        public IEnumerator ABoxOfTheGamesOwnCanBeClicked()
        {
            yield return Open("panel");
            yield return _hands.Click("Tab");
            yield return Hands.See("You pressed Tab", 2f);
        }

        /// <summary><b>What breaks if this fails:</b> a click lands while the screen is black, where no player could aim it.</summary>
        [UnityTest]
        public IEnumerator AClickWaitsForAFadeToGo([Values("canvas", "panel")] string interfaceName)
        {
            yield return Open(interfaceName);
            _screens.Fade(1.5f);
            yield return null;
            float began = Time.realtimeSinceStartup;
            yield return _hands.Click("Options");
            Assert.That(Time.realtimeSinceStartup - began, Is.GreaterThan(1.2f));
            yield return Hands.See("You pressed Options", 2f);
            _screens.Fade(60f);
            yield return null;
            string? why = null;
            yield return Failing(_hands.Click("Options"), message => why = message);
            Assert.That(why, Does.Contain("it is hidden behind \"Fade\""));
        }

        /// <summary>A game with both interfaces may fade the one with the other.</summary>
        [UnityTest]
        public IEnumerator AFadeInTheOtherInterfaceHidesToo([Values("canvas", "panel")] string interfaceName)
        {
            yield return Open(interfaceName);
            GameObject fade = new GameObject("Other fade");
            fade.transform.SetParent(_game.transform);
            fade.SetActive(false);
            if (interfaceName == "panel")
            {
                Canvas canvas = fade.AddComponent<Canvas>();
                canvas.renderMode = RenderMode.ScreenSpaceOverlay;
                canvas.sortingOrder = 10;
                UnityEngine.UI.Image black = new GameObject("Black").AddComponent<UnityEngine.UI.Image>();
                black.transform.SetParent(fade.transform, false);
                black.rectTransform.sizeDelta = new Vector2(9000f, 9000f);
                black.color = Color.black;
                black.raycastTarget = false;
            }
            else
            {
                PanelSettings settings = ScriptableObject.CreateInstance<PanelSettings>();
                settings.themeStyleSheet = Resources.Load<ThemeStyleSheet>("KitGame");
                settings.sortingOrder = 10f;
                fade.AddComponent<UIDocument>().panelSettings = settings;
            }
            fade.SetActive(true);
            if (interfaceName == "canvas")
            {
                VisualElement black = new VisualElement { name = "Black", pickingMode = PickingMode.Ignore };
                black.style.flexGrow = 1f;
                black.style.backgroundColor = Color.black;
                VisualElement root = fade.GetComponent<UIDocument>().rootVisualElement;
                root.pickingMode = PickingMode.Ignore;
                root.style.flexGrow = 1f;
                root.Add(black);
            }
            yield return null;
            yield return null;
            string? why = null;
            yield return Failing(_hands.Click("Options"), message => why = message);
            Assert.That(why, Is.Not.Null.And.Contains("it is hidden behind \"Black\""));
        }

        [UnityTest]
        public IEnumerator ATriggerIsSqueezedAndLetGo([Values("lt", "rt")] string name)
        {
            float most = 0f;
            void Look() => most = Mathf.Max(most, (name == "lt" ? Gamepad.current?.leftTrigger : Gamepad.current?.rightTrigger)?.ReadValue() ?? 0f);
            InputSystem.onAfterUpdate += Look;
            try
            {
                yield return _hands.Pad(name, 0.2f);
            }
            finally
            {
                InputSystem.onAfterUpdate -= Look;
            }
            Assert.That(most, Is.EqualTo(1f));
            Assert.That((name == "lt" ? Gamepad.current.leftTrigger : Gamepad.current.rightTrigger).ReadValue(), Is.Zero);
        }

        /// <summary><b>What breaks if this fails:</b> nothing can be done while a stick or a key is held.</summary>
        [UnityTest]
        public IEnumerator WhatIsHeldStaysHeldWhileOtherThingsHappen()
        {
            yield return _hands.HoldStick(true, Vector2.up);
            yield return _hands.HoldPad("rt");
            yield return _hands.HoldKey("w");
            yield return _hands.Pad("a");
            yield return _hands.Key("space");
            Assert.That(Gamepad.current.leftStick.ReadValue().y, Is.EqualTo(1f).Within(0.01f));
            Assert.That(Gamepad.current.rightTrigger.ReadValue(), Is.EqualTo(1f));
            Assert.That(Keyboard.current.wKey.isPressed, Is.True);
            yield return _hands.LetGo("key w");
            Assert.That(Keyboard.current.wKey.isPressed, Is.False);
            Assert.That(Gamepad.current.rightTrigger.ReadValue(), Is.EqualTo(1f));
            yield return _hands.LetGo();
            Assert.That(Gamepad.current.leftStick.ReadValue(), Is.EqualTo(Vector2.zero));
            string? why = null;
            yield return Failing(_hands.LetGo("key w"), message => why = message);
            Assert.That(why, Does.Contain("isn't held"));
        }

        [UnityTest]
        public IEnumerator TheMouseTurnsUntilItIsLetGo()
        {
            float turned = 0f;
            void Look() => turned += UnityEngine.InputSystem.LowLevel.InputState.currentUpdateType == UnityEngine.InputSystem.LowLevel.InputUpdateType.Dynamic ? Mouse.current.delta.ReadValue().x : 0f;
            InputSystem.onAfterUpdate += Look;
            try
            {
                yield return _hands.HoldTurn(new Vector2(500f, 0f));
                float end = Time.realtimeSinceStartup + 1f;
                while (Time.realtimeSinceStartup < end)
                {
                    yield return null;
                }
                Assert.That(turned, Is.InRange(400f, 800f));
                yield return _hands.LetGo();
                float after = turned;
                yield return _hands.Key("w");
                Assert.That(turned, Is.EqualTo(after));
            }
            finally
            {
                InputSystem.onAfterUpdate -= Look;
            }
        }

        /// <summary><b>What breaks if this fails:</b> a test presses the key an action was on before the player changed it.</summary>
        [UnityTest]
        public IEnumerator AnActionIsPressedOnWhateverItIsSetTo()
        {
            InputAction jump = new InputAction("leap", InputActionType.Button, "<Keyboard>/space");
            jump.AddBinding("<Gamepad>/leftStick/up");
            InputAction move = new InputAction("wander", InputActionType.Value);
            move.AddCompositeBinding("2DVector").With("up", "<Keyboard>/w").With("left", "<Keyboard>/a");
            List<string> pressed = new List<string>();
            jump.performed += context => pressed.Add(context.control.name);
            move.performed += context => pressed.Add(context.control.name);
            jump.Enable();
            move.Enable();
            try
            {
                yield return _hands.Action("leap");
                jump.ApplyBindingOverride(0, "<Mouse>/rightButton");
                yield return _hands.Action("leap");
                yield return _hands.Action("leap", onPad: true);
                yield return _hands.Action("wander:left");
                Assert.That(pressed, Is.EqualTo(new[] { "space", "rightButton", "up", "a" }));
                string? why = null;
                yield return Failing(_hands.Action("wander"), message => why = message);
                Assert.That(why, Does.Contain("wander:up, wander:left"));
                jump.Disable();
                yield return Failing(_hands.Action("leap"), message => why = message);
                Assert.That(why, Does.Contain("listens to no action \"leap\""));
            }
            finally
            {
                jump.Dispose();
                move.Dispose();
            }
        }

        /// <summary><b>What breaks if this fails:</b> the hands' own event system hides that a game forgot its own.</summary>
        [UnityTest]
        public IEnumerator ACanvasWithoutAnEventSystemFails()
        {
            yield return Open("canvas");
            Object.Destroy(Object.FindAnyObjectByType<EventSystem>().gameObject);
            new GameObject("Panel", typeof(UIDocument)).transform.SetParent(_game.transform);
            yield return null;
            yield return _hands.Point(Vector2.one);
            string? why = null;
            yield return Failing(_hands.Click("Options"), message => why = message);
            Assert.That(why, Does.Contain("no EventSystem"));
        }

        /// <summary>Runs something to its failure, as the test runner would, and says what the failure was.</summary>
        private static IEnumerator Failing(IEnumerator what, System.Action<string> failed)
        {
            Stack<IEnumerator> doing = new Stack<IEnumerator>();
            doing.Push(what);
            while (doing.Count > 0)
            {
                bool more;
                try
                {
                    more = doing.Peek().MoveNext();
                }
                catch (HandsFailedException failure)
                {
                    failed(failure.Message);
                    yield break;
                }
                if (!more)
                {
                    doing.Pop();
                }
                else if (doing.Peek().Current is IEnumerator within)
                {
                    doing.Push(within);
                }
                else
                {
                    yield return null;
                }
            }
        }
    }
}

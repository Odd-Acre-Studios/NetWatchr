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

using System.Collections;
using System.Collections.Generic;
using NUnit.Framework;
using OddAcre.NetWatchr;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.TestTools;
using UnityEngine.UIElements;

namespace OddAcre.KitGame.PlayTests
{
    /// <summary>The same hands in a game's own play tests, in the editor and without a window.</summary>
    public sealed class HandsTests
    {
        private Hands _hands = null!;
        private GameObject _game = null!;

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
            IScreens screens = interfaceName == "canvas" ? _game.AddComponent<CanvasScreens>() : (IScreens)_game.AddComponent<PanelScreens>();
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

using System;
using UnityEngine;
using UnityEngine.UIElements;

namespace OddAcre.KitGame
{
    /// <summary>The same screens in UI Toolkit.</summary>
    public sealed class PanelScreens : MonoBehaviour, IScreens
    {
        private VisualElement _root = null!;
        private VisualElement _screen = null!;
        private Label _note = null!;

        public event Action<string>? Chosen;

        public event Action<string>? Named;

        private void Awake()
        {
            PanelSettings settings = ScriptableObject.CreateInstance<PanelSettings>();
            settings.name = "Panel settings";
            settings.scaleMode = PanelScaleMode.ScaleWithScreenSize;
            settings.referenceResolution = new Vector2Int(1280, 720);
            settings.themeStyleSheet = Resources.Load<ThemeStyleSheet>("KitGame");
            GameObject holder = new GameObject("Panel");
            holder.transform.SetParent(transform);
            holder.SetActive(false);
            UIDocument document = holder.AddComponent<UIDocument>();
            document.panelSettings = settings;
            holder.SetActive(true);
            _root = document.rootVisualElement;
            _root.style.flexGrow = 1f;
            _root.pickingMode = PickingMode.Ignore;
        }

        public void Title(string save)
        {
            Clear("Kit Game, panel");
            _screen.Add(Say(save));
            // Headings that say the same as a button: one leaves the mouse to the screen under it, one takes it itself, as Unity's labels do.
            _screen.Add(Say("Options"));
            Label credits = Say("Credits");
            credits.pickingMode = PickingMode.Position;
            _screen.Add(credits);
            Button("New game");
            Button("<b>Options</b>");
            Button("Credits").SetEnabled(false);
            Tab("Tab");
            Button("Nothing");
            Button("Fade");
            VisualElement fog = new VisualElement { name = "Fog" };
            fog.style.position = Position.Absolute;
            fog.style.left = fog.style.right = fog.style.top = fog.style.bottom = 0f;
            fog.style.backgroundColor = new Color(0f, 0f, 0f, 0.2f);
            VisualElement under = new VisualElement();
            under.Add(Button("Covered"));
            under.Add(fog);
            _screen.Add(under);
            Button("Twice");
            Button("Twice");
            Button("Other interface");
            _screen.Add(_note);
        }

        public void AskName()
        {
            Clear("Who are you?");
            TextField field = new TextField { name = "Name" };
            field.style.width = 400f;
            _screen.Add(field);
            Button start = Button("Start");
            start.SetEnabled(false);
            field.RegisterValueChangedCallback(change => start.SetEnabled(change.newValue.Length > 0));
            start.clicked += () => Named?.Invoke(field.value);
        }

        public void World(string greeting)
        {
            Clear(greeting);
            _screen.Add(_note);
        }

        public void Note(string text) => _note.text = text;

        public void Fade(float seconds)
        {
            VisualElement fade = Filling("Fade");
            fade.pickingMode = PickingMode.Ignore;
            fade.style.backgroundColor = Color.black;
            _root.Add(fade);
            fade.schedule.Execute(fade.RemoveFromHierarchy).StartingIn((long)(seconds * 1000f));
        }

        public void Hide() => _root.style.display = DisplayStyle.None;

        private void Clear(string title)
        {
            _root.style.display = DisplayStyle.Flex;
            _root.Clear();
            // Takes the mouse, as a screen does that keeps clicks from whatever lies under it.
            _screen = Filling("Screen");
            _screen.style.alignItems = Align.Center;
            _screen.style.justifyContent = Justify.Center;
            _root.Add(_screen);
            _screen.Add(Say(title));
            _note = Say(string.Empty);
        }

        private Button Button(string words)
        {
            Button button = new Button { text = words };
            button.style.width = 300f;
            button.style.height = 36f;
            button.style.fontSize = 22f;
            button.clicked += () => Chosen?.Invoke(words.Replace("<b>", string.Empty).Replace("</b>", string.Empty));
            _screen.Add(button);
            return button;
        }

        /// <summary>A box of the game's own that answers to the mouse, with its words inside. Unity doesn't know it as a control.</summary>
        private void Tab(string words)
        {
            VisualElement tab = new VisualElement { name = words };
            tab.Add(Say(words));
            tab.RegisterCallback<PointerDownEvent>(_ => Chosen?.Invoke(words));
            _screen.Add(tab);
        }

        private static VisualElement Filling(string name)
        {
            VisualElement element = new VisualElement { name = name };
            element.style.position = Position.Absolute;
            element.style.left = element.style.right = element.style.top = element.style.bottom = 0f;
            return element;
        }

        private static Label Say(string words)
        {
            Label label = new Label(words) { pickingMode = PickingMode.Ignore };
            label.style.fontSize = 22f;
            label.style.color = Color.white;
            return label;
        }
    }
}

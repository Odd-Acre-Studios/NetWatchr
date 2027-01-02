using System;
using UnityEngine;
using UnityEngine.UIElements;

namespace OddAcre.KitGame
{
    /// <summary>The same screens in UI Toolkit.</summary>
    public sealed class PanelScreens : MonoBehaviour, IScreens
    {
        private VisualElement _root = null!;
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
            _root.style.alignItems = Align.Center;
            _root.style.justifyContent = Justify.Center;
            _root.pickingMode = PickingMode.Ignore;
        }

        public void Title(string save)
        {
            Clear("Kit Game, panel");
            _root.Add(Say(save));
            Button("New game");
            Button("<b>Options</b>");
            Button("Credits").SetEnabled(false);
            VisualElement fog = new VisualElement { name = "Fog" };
            fog.style.position = Position.Absolute;
            fog.style.left = fog.style.right = fog.style.top = fog.style.bottom = 0f;
            fog.style.backgroundColor = new Color(0f, 0f, 0f, 0.2f);
            VisualElement under = new VisualElement();
            under.Add(Button("Covered"));
            under.Add(fog);
            _root.Add(under);
            Button("Twice");
            Button("Twice");
            Button("Other interface");
            _root.Add(_note);
        }

        public void AskName()
        {
            Clear("Who are you?");
            TextField field = new TextField { name = "Name" };
            field.style.width = 400f;
            _root.Add(field);
            Button start = Button("Start");
            start.SetEnabled(false);
            field.RegisterValueChangedCallback(change => start.SetEnabled(change.newValue.Length > 0));
            start.clicked += () => Named?.Invoke(field.value);
        }

        public void World(string greeting)
        {
            Clear(greeting);
            _root.Add(_note);
        }

        public void Note(string text) => _note.text = text;

        public void Hide() => _root.style.display = DisplayStyle.None;

        private void Clear(string title)
        {
            _root.style.display = DisplayStyle.Flex;
            _root.Clear();
            _root.Add(Say(title));
            _note = Say(string.Empty);
        }

        private Button Button(string words)
        {
            Button button = new Button { text = words };
            button.style.width = 300f;
            button.style.height = 50f;
            button.style.fontSize = 24f;
            button.clicked += () => Chosen?.Invoke(words.Replace("<b>", string.Empty).Replace("</b>", string.Empty));
            _root.Add(button);
            return button;
        }

        private static Label Say(string words)
        {
            Label label = new Label(words) { pickingMode = PickingMode.Ignore };
            label.style.fontSize = 28f;
            label.style.color = Color.white;
            return label;
        }
    }
}

using System;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem.UI;
using UnityEngine.UI;

namespace OddAcre.KitGame
{
    /// <summary>The screens in uGUI, with plain text and TextMesh Pro beside each other.</summary>
    public sealed class CanvasScreens : MonoBehaviour, IScreens
    {
        private Transform _canvas = null!;
        private Text _note = null!;
        private Font _font = null!;

        public event Action<string>? Chosen;

        public event Action<string>? Named;

        private void Awake()
        {
            new GameObject("Event system", typeof(EventSystem), typeof(InputSystemUIInputModule)).transform.SetParent(transform);
            GameObject canvas = new GameObject("Canvas", typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster));
            canvas.transform.SetParent(transform);
            CanvasScaler scaler = canvas.GetComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1280f, 720f);
            canvas.GetComponent<Canvas>().renderMode = RenderMode.ScreenSpaceOverlay;
            _canvas = canvas.transform;
            _font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
        }

        public void Title(string save)
        {
            Clear("Kit Game, canvas");
            Say(save, 250);
            Button("New game", 150);
            Button("Options", 90, rich: true);
            Button("Credits", 30).interactable = false;
            Button("Covered", -30);
            Box("Fog", -30, 300, 50, new Color(0f, 0f, 0f, 0.2f));
            Button("Twice", -90);
            Button("Twice", -150);
            Button("Other interface", -210);
            Button("Nothing", 30, across: 350);
            Button("Fade", -30, across: 350);
        }

        public void AskName()
        {
            Clear("Who are you?");
            TMP_InputField field = Box("Name", 60, 400, 50, Color.white).AddComponent<TMP_InputField>();
            TextMeshProUGUI text = Rich(field.transform, string.Empty, Color.black);
            field.textViewport = (RectTransform)field.transform;
            field.textComponent = text;
            Button start = Button("Start", -30);
            start.interactable = false;
            field.onValueChanged.AddListener(name => start.interactable = name.Length > 0);
            start.onClick.AddListener(() => Named?.Invoke(field.text));
        }

        public void World(string greeting) => Clear(greeting);

        public void Note(string text) => _note.text = text;

        public void Fade(float seconds)
        {
            Image fade = Box("Fade", 0, 4000, 4000, Color.black).GetComponent<Image>();
            fade.raycastTarget = false;
            Destroy(fade.gameObject, seconds);
        }

        public void Hide() => _canvas.gameObject.SetActive(false);

        private void Clear(string title)
        {
            _canvas.gameObject.SetActive(true);
            foreach (Transform child in _canvas)
            {
                child.gameObject.SetActive(false);
                Destroy(child.gameObject);
            }
            Say(title, 310);
            _note = Say(string.Empty, -300);
        }

        private Button Button(string words, float height, bool rich = false, float across = 0)
        {
            Button button = Box(words, height, 300, 50, new Color(0.2f, 0.3f, 0.5f)).AddComponent<Button>();
            ((RectTransform)button.transform).anchoredPosition += new Vector2(across, 0f);
            if (rich)
            {
                Rich(button.transform, "<b>" + words + "</b>", Color.white);
            }
            else
            {
                Plain(button.transform, words);
            }
            button.onClick.AddListener(() => Chosen?.Invoke(words));
            return button;
        }

        private GameObject Box(string name, float height, float width, float tall, Color color)
        {
            GameObject box = new GameObject(name, typeof(RectTransform), typeof(Image));
            box.transform.SetParent(_canvas, false);
            RectTransform rect = (RectTransform)box.transform;
            rect.anchoredPosition = new Vector2(0f, height);
            rect.sizeDelta = new Vector2(width, tall);
            box.GetComponent<Image>().color = color;
            return box;
        }

        private Text Say(string words, float height)
        {
            Text text = Plain(_canvas, words);
            text.rectTransform.anchorMin = text.rectTransform.anchorMax = new Vector2(0.5f, 0.5f);
            text.rectTransform.anchoredPosition = new Vector2(0f, height);
            text.rectTransform.sizeDelta = new Vector2(900f, 50f);
            return text;
        }

        private Text Plain(Transform parent, string words)
        {
            Text text = Filling<Text>(parent);
            text.font = _font;
            text.fontSize = 28;
            text.alignment = TextAnchor.MiddleCenter;
            text.raycastTarget = false;
            text.text = words;
            return text;
        }

        private static TextMeshProUGUI Rich(Transform parent, string words, Color color)
        {
            TextMeshProUGUI text = Filling<TextMeshProUGUI>(parent);
            text.fontSize = 28f;
            text.alignment = TextAlignmentOptions.Center;
            text.color = color;
            text.text = words;
            return text;
        }

        private static T Filling<T>(Transform parent) where T : Graphic
        {
            T graphic = new GameObject("Text", typeof(RectTransform)).AddComponent<T>();
            graphic.transform.SetParent(parent, false);
            graphic.rectTransform.anchorMin = Vector2.zero;
            graphic.rectTransform.anchorMax = Vector2.one;
            graphic.rectTransform.offsetMin = graphic.rectTransform.offsetMax = Vector2.zero;
            return graphic;
        }
    }
}

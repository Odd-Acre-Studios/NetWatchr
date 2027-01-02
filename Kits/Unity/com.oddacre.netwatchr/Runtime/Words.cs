using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using UnityEngine.UIElements;
using Image = UnityEngine.UI.Image;

namespace OddAcre.NetWatchr
{
    /// <summary>
    /// Words a player can see on the screen now, in either kind of Unity interface (uGUI or UI Toolkit), and whether a click
    /// on them would reach them.
    /// </summary>
    internal abstract class Words
    {
        private const float Faintest = 0.05f;
        private const float Solid = 0.95f;
        private static readonly Regex Marks = new Regex("<[^<>]+>");
        private static readonly Regex Spaces = new Regex("\\s+");

        /// <summary>Their middle on the screen, in pixels from the bottom left, as the mouse is.</summary>
        public abstract Vector2 Middle { get; }

        /// <summary>Why a click on their middle wouldn't work for a player, or null when it would.</summary>
        public abstract string? InTheWay();

        /// <summary>Whether they belong to something Unity knows as a control, and not only to text or a box that may take a click.</summary>
        public abstract bool IsControl { get; }

        /// <summary>Every word on the screen, and whether somebody is writing: what a player would see change.</summary>
        public static string All()
        {
            IEnumerable<string> canvases = UnityEngine.Object.FindObjectsByType<Graphic>(FindObjectsInactive.Exclude)
                .Where(each => TextOf(each) != null && each.canvas != null && CanvasWords.IsShown(each)).Select(each => TextOf(each)!);
            IEnumerable<string> panels = Documents().SelectMany(each => each.Query<TextElement>().ToList()).Where(PanelWords.IsShown).Select(each => each.text);
            return string.Join("\n", canvases.Concat(panels).OrderBy(each => each, StringComparer.Ordinal)) + "\n" + IsWriting();
        }

        /// <summary>Everything on the screen that says exactly this, whatever its case and markup.</summary>
        public static List<Words> Find(string words)
        {
            string wanted = Plain(words);
            List<Words> found = new List<Words>();
            foreach (Graphic graphic in UnityEngine.Object.FindObjectsByType<Graphic>(FindObjectsInactive.Exclude))
            {
                string? text = TextOf(graphic);
                if (text != null && Plain(text) == wanted && graphic.canvas != null && CanvasWords.IsShown(graphic))
                {
                    found.Add(new CanvasWords(graphic));
                }
            }
            foreach (VisualElement root in Documents())
            {
                found.AddRange(root.Query<TextElement>().ToList().Where(each => Plain(each.text) == wanted && PanelWords.IsShown(each)).Select(each => new PanelWords(each)));
            }
            return found.Where(each => each.Middle.x >= 0f && each.Middle.y >= 0f && each.Middle.x < Screen.width && each.Middle.y < Screen.height).ToList();
        }

        /// <summary>Whether a text field in either interface has the focus, so that letters go somewhere.</summary>
        public static bool IsWriting()
        {
            GameObject? chosen = EventSystem.current == null ? null : EventSystem.current.currentSelectedGameObject;
            if (chosen != null && ((chosen.TryGetComponent(out TMP_InputField rich) && rich.isFocused) || (chosen.TryGetComponent(out InputField plain) && plain.isFocused)))
            {
                return true;
            }
            return UnityEngine.Object.FindObjectsByType<UIDocument>(FindObjectsInactive.Exclude)
                .Select(each => each.rootVisualElement?.focusController?.focusedElement as VisualElement)
                .Any(each => each != null && (each is ITextEdition || each.Q(className: TextField.ussClassName) != null || each.GetFirstAncestorOfType<TextField>() != null));
        }

        private static IEnumerable<VisualElement> Documents() => UnityEngine.Object.FindObjectsByType<UIDocument>(FindObjectsInactive.Exclude)
            .Select(each => each.rootVisualElement).Where(each => each?.panel != null);

        private static string? TextOf(Graphic graphic) => graphic is TMP_Text rich ? rich.text : graphic is Text plain ? plain.text : null;

        private static string Hidden(string name) => "it is hidden behind " + (string.IsNullOrEmpty(name) ? "something without a name" : "\"" + name + "\"");

        /// <summary>A plain color over this place in an interface drawn above this one, whether or not it takes the mouse: a black screen that fades, say.</summary>
        private static string? PanelAbove(Vector2 at, float order, IPanel? own)
        {
            foreach (UIDocument document in UnityEngine.Object.FindObjectsByType<UIDocument>(FindObjectsInactive.Exclude))
            {
                VisualElement? root = document.rootVisualElement;
                if (root?.panel != null && root.panel != own && document.panelSettings.targetTexture == null && document.panelSettings.sortingOrder > order
                    && SolidAt(root, RuntimePanelUtils.ScreenToPanel(root.panel, new Vector2(at.x, Screen.height - at.y)), 1f) is { } above)
                {
                    return Hidden(above.name);
                }
            }
            return null;
        }

        private static VisualElement? SolidAt(VisualElement element, Vector2 at, float alpha)
        {
            alpha *= element.resolvedStyle.opacity;
            if (alpha < Solid || element.resolvedStyle.display == DisplayStyle.None)
            {
                return null;
            }
            return element.resolvedStyle.visibility == Visibility.Visible && element.resolvedStyle.backgroundColor.a * alpha >= Solid && element.worldBound.Contains(at)
                ? element : element.hierarchy.Children().Select(each => SolidAt(each, at, alpha)).FirstOrDefault(each => each != null);
        }

        private static string Covered(string name, string otherwise) => "it is covered by " + (string.IsNullOrEmpty(name) ? otherwise : "\"" + name + "\"");

        private static string Plain(string text) => Spaces.Replace(Marks.Replace(text ?? string.Empty, string.Empty), " ").Trim().ToUpperInvariant();

        /// <summary>What a click at this place reaches first, by the game's own event system; null without one or with nothing there.</summary>
        private static RaycastResult? First(Vector2 at)
        {
            if (EventSystem.current == null)
            {
                return null;
            }
            List<RaycastResult> hits = new List<RaycastResult>();
            EventSystem.current.RaycastAll(new PointerEventData(EventSystem.current) { position = at }, hits);
            return hits.Count > 0 ? hits[0] : (RaycastResult?)null;
        }

        private sealed class CanvasWords : Words
        {
            private readonly Graphic _text;

            public CanvasWords(Graphic text) => _text = text;

            public override Vector2 Middle
            {
                get
                {
                    RectTransform rect = _text.rectTransform;
                    Canvas canvas = _text.canvas.rootCanvas;
                    return RectTransformUtility.WorldToScreenPoint(Camera(canvas), rect.TransformPoint(rect.rect.center));
                }
            }

            public override bool IsControl => Control() != null;

            public static bool IsShown(Graphic text) => text.isActiveAndEnabled && text.canvas.isActiveAndEnabled && !text.canvasRenderer.cull && Alpha(text) > Faintest;

            private static float Alpha(Graphic graphic)
            {
                float alpha = graphic.color.a;
                foreach (CanvasGroup group in graphic.GetComponentsInParent<CanvasGroup>())
                {
                    alpha *= group.alpha;
                    if (group.ignoreParentGroups)
                    {
                        break;
                    }
                }
                return alpha * graphic.canvasRenderer.GetAlpha();
            }

            public override string? InTheWay()
            {
                if (EventSystem.current == null || EventSystem.current.name == Hands.ListenerName)
                {
                    return "the game has no EventSystem, so its interface hears no mouse";
                }
                GameObject? control = Control();
                if (control == null)
                {
                    return "nothing there takes a click";
                }
                if (control.TryGetComponent(out Selectable selectable) && !selectable.IsInteractable())
                {
                    return "it is disabled";
                }
                GameObject? hit = First(Middle)?.gameObject;
                return hit == null ? "it takes no mouse at all"
                    : hit == control || hit.transform.IsChildOf(control.transform) ? Behind()
                    : Covered(hit.name, "something without a name");
            }

            /// <summary>A picture may be clear anywhere, so only a plain color counts.</summary>
            public static bool IsSolid(Graphic graphic) =>
                (graphic is Image image ? image.sprite == null : graphic is RawImage raw && raw.texture == null) && graphic.canvas != null && IsShown(graphic) && Alpha(graphic) >= Solid;

            private string? Behind()
            {
                Vector2 at = Middle;
                Canvas canvas = _text.canvas.rootCanvas;
                Graphic? above = UnityEngine.Object.FindObjectsByType<Graphic>(FindObjectsInactive.Exclude)
                    .FirstOrDefault(each => IsSolid(each) && IsAbove(each)
                        && RectTransformUtility.RectangleContainsScreenPoint(each.rectTransform, at, Camera(each.canvas.rootCanvas)));
                return above != null ? Hidden(above.name)
                    : PanelAbove(at, canvas.renderMode == RenderMode.ScreenSpaceOverlay ? canvas.sortingOrder : float.NegativeInfinity, null);
            }

            private bool IsAbove(Graphic other)
            {
                if (other.canvas == _text.canvas)
                {
                    return other.depth > _text.depth;
                }
                bool isOverlay = other.canvas.rootCanvas.renderMode == RenderMode.ScreenSpaceOverlay;
                return isOverlay == (_text.canvas.rootCanvas.renderMode == RenderMode.ScreenSpaceOverlay) ? other.canvas.renderOrder > _text.canvas.renderOrder : isOverlay;
            }

            private static Camera? Camera(Canvas canvas) => canvas.renderMode == RenderMode.ScreenSpaceOverlay ? null : canvas.worldCamera;

            private GameObject? Control()
            {
                Selectable selectable = _text.GetComponentInParent<Selectable>();
                return selectable != null ? selectable.gameObject
                    : ExecuteEvents.GetEventHandler<IPointerClickHandler>(_text.gameObject) ?? ExecuteEvents.GetEventHandler<IPointerDownHandler>(_text.gameObject);
            }
        }

        private sealed class PanelWords : Words
        {
            private readonly TextElement _text;

            /// <summary>
            /// What these words are written on: the nearest part that can have the focus, as every control of Unity's can. Unity doesn't say
            /// whether anything else answers to a click.
            /// </summary>
            private readonly VisualElement? _control;

            public PanelWords(TextElement text)
            {
                _text = text;
                for (VisualElement? at = text; at != null && _control == null; at = at.hierarchy.parent)
                {
                    _control = at.focusable && !(at is ScrollView) ? at : null;
                }
            }

            public override bool IsControl => _control != null;

            public override Vector2 Middle
            {
                get
                {
                    Vector2 corner = RuntimePanelUtils.ScreenToPanel(_text.panel, Vector2.zero);
                    Vector2 step = (RuntimePanelUtils.ScreenToPanel(_text.panel, new Vector2(1000f, 1000f)) - corner) / 1000f;
                    Vector2 at = _text.worldBound.center;
                    return new Vector2((at.x - corner.x) / step.x, Screen.height - (at.y - corner.y) / step.y);
                }
            }

            public static bool IsShown(TextElement text)
            {
                float alpha = 1f;
                for (VisualElement? at = text; at != null; at = at.hierarchy.parent)
                {
                    alpha *= at.resolvedStyle.opacity;
                    if (at.resolvedStyle.display == DisplayStyle.None || alpha < Faintest)
                    {
                        return false;
                    }
                }
                return text.resolvedStyle.visibility == Visibility.Visible && text.worldBound.width > 1f && text.worldBound.height > 1f;
            }

            public override string? InTheWay()
            {
                if (!_text.enabledInHierarchy)
                {
                    return "it is disabled";
                }
                Vector2 at = Middle;
                GameObject? hit = First(at)?.gameObject;
                if (hit != null && !(hit.TryGetComponent(out PanelEventHandler handler) && handler.panel == _text.panel))
                {
                    return Covered(hit.name, "another panel");
                }
                VisualElement? picked = _text.panel.Pick(_text.worldBound.center);
                VisualElement on = _control ?? _text;
                return picked == null ? "nothing there takes a click"
                    : picked == on || on.Contains(picked) ? Behind()
                    : !picked.Contains(on) ? Covered(picked.name, "a " + picked.GetType().Name)
                    : _control != null || IsScreen(picked) ? "nothing there takes a click"
                    : Behind();
            }

            /// <summary>Something that fills the whole screen takes the mouse for itself, not for the words on it.</summary>
            private static bool IsScreen(VisualElement element)
            {
                Rect all = element.panel.visualTree.worldBound, its = element.worldBound;
                return its.xMin <= all.xMin + 1f && its.yMin <= all.yMin + 1f && its.xMax >= all.xMax - 1f && its.yMax >= all.yMax - 1f;
            }

            /// <summary>What is drawn later, over these words: whatever comes after them, or after something they are in.</summary>
            private string? Behind()
            {
                for (VisualElement at = _text; at.hierarchy.parent != null; at = at.hierarchy.parent)
                {
                    VisualElement parent = at.hierarchy.parent;
                    float alpha = 1f;
                    for (VisualElement? up = parent; up != null; up = up.hierarchy.parent)
                    {
                        alpha *= up.resolvedStyle.opacity;
                    }
                    VisualElement? above = parent.hierarchy.Children().Skip(parent.hierarchy.IndexOf(at) + 1)
                        .Select(each => SolidAt(each, _text.worldBound.center, alpha)).FirstOrDefault(each => each != null);
                    if (above != null)
                    {
                        return Hidden(above.name);
                    }
                }
                UIDocument? own = UnityEngine.Object.FindObjectsByType<UIDocument>(FindObjectsInactive.Exclude).FirstOrDefault(each => each.rootVisualElement?.panel == _text.panel);
                float order = own == null ? 0f : own.panelSettings.sortingOrder;
                Vector2 middle = Middle;
                Graphic? canvas = UnityEngine.Object.FindObjectsByType<Graphic>(FindObjectsInactive.Exclude)
                    .FirstOrDefault(each => CanvasWords.IsSolid(each) && each.canvas.rootCanvas.renderMode == RenderMode.ScreenSpaceOverlay && each.canvas.rootCanvas.sortingOrder > order
                        && RectTransformUtility.RectangleContainsScreenPoint(each.rectTransform, middle, null));
                return canvas != null ? Hidden(canvas.name) : PanelAbove(middle, order, _text.panel);
            }
        }
    }
}

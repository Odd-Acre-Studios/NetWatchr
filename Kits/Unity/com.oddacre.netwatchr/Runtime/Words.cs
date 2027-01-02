using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using UnityEngine.UIElements;

namespace OddAcre.NetWatchr
{
    /// <summary>
    /// Words a player can see on the screen now, in either kind of Unity interface (uGUI or UI Toolkit), and whether a click
    /// on them would reach them.
    /// </summary>
    internal abstract class Words
    {
        private const float Faintest = 0.05f;
        private static readonly Regex Marks = new Regex("<[^<>]+>");
        private static readonly Regex Spaces = new Regex("\\s+");

        /// <summary>Their middle on the screen, in pixels from the bottom left, as the mouse is.</summary>
        public abstract Vector2 Middle { get; }

        /// <summary>Why a click on their middle wouldn't work for a player, or null when it would.</summary>
        public abstract string? InTheWay();

        /// <summary>Everything on the screen that says exactly this, whatever its case and markup.</summary>
        public static List<Words> Find(string words)
        {
            string wanted = Plain(words);
            List<Words> found = new List<Words>();
            foreach (Graphic graphic in UnityEngine.Object.FindObjectsByType<Graphic>(FindObjectsInactive.Exclude))
            {
                string? text = graphic is TMP_Text rich ? rich.text : graphic is Text plain ? plain.text : null;
                if (text != null && Plain(text) == wanted && graphic.canvas != null && CanvasWords.IsShown(graphic))
                {
                    found.Add(new CanvasWords(graphic));
                }
            }
            foreach (UIDocument document in UnityEngine.Object.FindObjectsByType<UIDocument>(FindObjectsInactive.Exclude))
            {
                if (document.rootVisualElement?.panel == null)
                {
                    continue;
                }
                found.AddRange(document.rootVisualElement.Query<TextElement>().ToList()
                    .Where(each => Plain(each.text) == wanted && PanelWords.IsShown(each)).Select(each => new PanelWords(each)));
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
                    return RectTransformUtility.WorldToScreenPoint(canvas.renderMode == RenderMode.ScreenSpaceOverlay ? null : canvas.worldCamera, rect.TransformPoint(rect.rect.center));
                }
            }

            public static bool IsShown(Graphic text)
            {
                float alpha = text.color.a;
                foreach (CanvasGroup group in text.GetComponentsInParent<CanvasGroup>())
                {
                    alpha *= group.alpha;
                    if (group.ignoreParentGroups)
                    {
                        break;
                    }
                }
                return text.isActiveAndEnabled && text.canvas.isActiveAndEnabled && !text.canvasRenderer.cull && alpha * text.canvasRenderer.GetAlpha() > Faintest;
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
                    : hit == control || hit.transform.IsChildOf(control.transform) ? null
                    : Covered(hit.name, "something without a name");
            }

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

            public PanelWords(TextElement text) => _text = text;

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
                return picked == null || picked == _text.panel.visualTree ? "nothing there takes a click"
                    : picked == _text || picked.FindCommonAncestor(_text) == picked || picked.FindCommonAncestor(_text) == _text ? null
                    : Covered(picked.name, "a " + picked.GetType().Name);
            }
        }
    }
}

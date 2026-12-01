using UnityEngine;
using UnityEngine.Events;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace ChronoWild.UI
{
    /// <summary>Shared look for runtime-built screens (death, ending, guide): fonts, colours and widgets.</summary>
    public static class UiKit
    {
        public static readonly Color Panel = new Color32(17, 24, 23, 240);
        public static readonly Color Secondary = new Color32(38, 51, 47, 255);
        public static readonly Color Accent = new Color32(232, 184, 111, 255);
        public static readonly Color Danger = new Color32(214, 64, 48, 255);
        public static readonly Color Ink = new Color32(25, 27, 21, 255);
        public static readonly Color Text = new Color32(242, 239, 227, 255);
        public static readonly Color Muted = new Color32(176, 192, 179, 255);

        static Font body, title;
        public static Font Body => body != null ? body : body = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
        public static Font Title => title != null ? title : title = Resources.Load<Font>("SurvivalGuide/NotoSans-CondensedBlack") ?? Body;

        public static Canvas Overlay(string name, int order)
        {
            var go = new GameObject(name, typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster));
            var canvas = go.GetComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = order;
            var scaler = go.GetComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920, 1080);
            scaler.matchWidthOrHeight = .5f;
            return canvas;
        }

        public static RectTransform Rect(Transform parent, string name, Vector2 position, Vector2 size)
        {
            var r = new GameObject(name, typeof(RectTransform)).GetComponent<RectTransform>();
            r.SetParent(parent, false);
            r.anchoredPosition = position;
            r.sizeDelta = size;
            return r;
        }

        public static RectTransform Stretch(RectTransform r)
        {
            r.anchorMin = Vector2.zero;
            r.anchorMax = Vector2.one;
            r.offsetMin = r.offsetMax = Vector2.zero;
            return r;
        }

        public static Image Image(Transform parent, string name, Color color, Vector2 position, Vector2 size)
        {
            var image = Rect(parent, name, position, size).gameObject.AddComponent<Image>();
            image.color = color;
            image.raycastTarget = false;
            return image;
        }

        public static Text Label(Transform parent, string value, bool titleFont, int size, Color color, Vector2 position, Vector2 dimensions,
            TextAnchor anchor = TextAnchor.MiddleCenter, bool shadow = false)
        {
            var text = Rect(parent, "Texto", position, dimensions).gameObject.AddComponent<Text>();
            text.font = titleFont ? Title : Body;
            text.fontSize = size;
            text.color = color;
            text.alignment = anchor;
            text.horizontalOverflow = HorizontalWrapMode.Wrap;
            text.verticalOverflow = VerticalWrapMode.Overflow;
            text.raycastTarget = false;
            text.text = value;
            if (shadow)
            {
                var s = text.gameObject.AddComponent<Shadow>();
                s.effectDistance = new Vector2(2, -3);
                s.effectColor = new Color(0, 0, 0, .85f);
            }
            return text;
        }

        public static Button Button(Transform parent, string label, Vector2 position, Vector2 size, UnityAction onClick, bool primary)
        {
            var image = Image(parent, label, primary ? Accent : Secondary, position, size);
            image.raycastTarget = true;
            var button = image.gameObject.AddComponent<Button>();
            button.targetGraphic = image;
            var colors = button.colors;
            colors.normalColor = Color.white;
            colors.highlightedColor = new Color(1.12f, 1.12f, 1.12f);
            colors.selectedColor = new Color(1.18f, 1.15f, 1.05f);
            colors.pressedColor = new Color(.8f, .8f, .8f);
            colors.colorMultiplier = 1.25f;
            button.colors = colors;
            Label(image.transform, label, true, 26, primary ? Ink : Text, Vector2.zero, size);
            button.onClick.AddListener(onClick);
            return button;
        }

        /// <summary>A vertical gradient texture (top colour → bottom colour) for full-screen backgrounds.</summary>
        public static Texture2D Gradient(Color top, Color bottom)
        {
            var texture = new Texture2D(1, 64, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp };
            for (int y = 0; y < 64; y++)
                texture.SetPixel(0, y, Color.Lerp(bottom, top, y / 63f));
            texture.Apply();
            return texture;
        }

        public static void EnsureEventSystem()
        {
            if (EventSystem.current != null || Object.FindAnyObjectByType<EventSystem>() != null)
                return;
            new GameObject("EventSystem", typeof(EventSystem), typeof(UnityEngine.InputSystem.UI.InputSystemUIInputModule));
        }
    }
}

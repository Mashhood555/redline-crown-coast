using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace Redline.UI
{
    public enum EventKind { Trap, Drift, Sprint }

    /// <summary>Small helpers for building the HUD in code, and its few sprites (drawn once at start).</summary>
    public static class UiKit
    {
        public static readonly Color Panel = new Color(0.04f, 0.05f, 0.07f, 0.72f);
        public static readonly Color White = new Color(0.97f, 0.97f, 0.97f);
        public static readonly Color Red = new Color(0.93f, 0.16f, 0.18f);
        public static readonly Color Dim = new Color(1f, 1f, 1f, 0.18f);

        public static readonly Color[] Medals =
        {
            Dim, new Color(0.8f, 0.5f, 0.25f), new Color(0.82f, 0.85f, 0.9f), new Color(1f, 0.8f, 0.15f)
        };

        /// <summary>Trap: red triangle. Drift: orange diamond. Sprint: blue circle. Each with a dark outline.</summary>
        public static void EventIcon(RectTransform rect, EventKind kind)
        {
            Sprite shape = kind == EventKind.Trap ? Triangle : kind == EventKind.Drift ? Diamond : Disc;
            Color colour = kind == EventKind.Trap ? Red : kind == EventKind.Drift ? new Color(1f, 0.65f, 0.05f) : new Color(0.15f, 0.6f, 1f);
            Image(rect, shape, new Color(0.02f, 0.02f, 0.03f));
            Image(Centre("Fill", rect, 0f, kind == EventKind.Trap ? -rect.sizeDelta.y * 0.04f : 0f,
                rect.sizeDelta.x * 0.7f, rect.sizeDelta.y * 0.7f), shape, colour);
        }

        static Sprite triangle, diamond;

        static Sprite Triangle => triangle != null ? triangle : triangle = Make(128, (x, y) =>
            Mathf.Min(y + 48f, (60f - y) * 0.5f - Mathf.Abs(x) * 0.866f));
        static Sprite Diamond => diamond != null ? diamond : diamond = Make(128, (x, y) => (62f - Mathf.Abs(x) - Mathf.Abs(y)) * 0.707f);

        public static RectTransform Rect(string name, Transform parent, Vector2 anchor, Vector2 position, Vector2 size)
        {
            var rect = (RectTransform)new GameObject(name, typeof(RectTransform)).transform;
            rect.SetParent(parent, false);
            rect.anchorMin = rect.anchorMax = rect.pivot = anchor;
            rect.anchoredPosition = position;
            rect.sizeDelta = size;
            return rect;
        }

        /// <summary>A rect placed by its centre, relative to the parent's centre.</summary>
        public static RectTransform Centre(string name, Transform parent, float x, float y, float w, float h) =>
            Rect(name, parent, new Vector2(0.5f, 0.5f), new Vector2(x, y), new Vector2(w, h));

        public static Image Image(RectTransform rect, Sprite sprite, Color colour)
        {
            var image = rect.gameObject.AddComponent<Image>();
            image.sprite = sprite;
            image.color = colour;
            image.raycastTarget = false;
            if (sprite != null && sprite.border != Vector4.zero) image.type = UnityEngine.UI.Image.Type.Sliced;
            return image;
        }

        public static TextMeshProUGUI Text(RectTransform rect, TMP_FontAsset font, float size, Color colour,
                                           TextAlignmentOptions alignment = TextAlignmentOptions.Center)
        {
            var text = rect.gameObject.AddComponent<TextMeshProUGUI>();
            text.font = font;
            text.fontSize = size;
            text.color = colour;
            text.alignment = alignment;
            text.fontStyle = FontStyles.Bold;
            text.textWrappingMode = TextWrappingModes.NoWrap;
            text.raycastTarget = false;
            return text;
        }

        static Sprite disc, ring, rounded, star, arrow;

        /// <summary>A filled circle.</summary>
        public static Sprite Disc => disc != null ? disc : disc = Make(256, (x, y) => 127f - Mathf.Sqrt(x * x + y * y));
        /// <summary>A circle outline, used filled radially for the rev arc.</summary>
        public static Sprite Ring => ring != null ? ring : ring = Make(256, (x, y) =>
        {
            float r = Mathf.Sqrt(x * x + y * y);
            return Mathf.Min(127f - r, r - 108f);
        });
        public static Sprite Rounded => rounded != null ? rounded : rounded = Make(48, (x, y) =>
        {
            float dx = Mathf.Max(Mathf.Abs(x) - 11.5f, 0f), dy = Mathf.Max(Mathf.Abs(y) - 11.5f, 0f);
            return 12f - Mathf.Sqrt(dx * dx + dy * dy);
        }, new Vector4(16f, 16f, 16f, 16f));
        public static Sprite Star => star != null ? star : star = Make(128, (x, y) =>
        {
            float angle = Mathf.Atan2(x, y), r = Mathf.Sqrt(x * x + y * y);
            float a = Mathf.Abs(Mathf.Repeat(angle + Mathf.PI / 5f, Mathf.PI * 2f / 5f) - Mathf.PI / 5f);
            // Distance to the edge from the outer tip (0, 62) to the inner corner.
            Vector2 p = new Vector2(Mathf.Sin(a), Mathf.Cos(a)) * r, tip = new Vector2(0f, 62f);
            Vector2 inner = new Vector2(Mathf.Sin(Mathf.PI / 5f), Mathf.Cos(Mathf.PI / 5f)) * 27f;
            Vector2 edge = (inner - tip).normalized;
            return (p.x - tip.x) * edge.y - (p.y - tip.y) * edge.x;
        });
        /// <summary>An arrowhead pointing up.</summary>
        public static Sprite Arrow => arrow != null ? arrow : arrow = Make(128, (x, y) =>
        {
            float sides = (55f - y) * 0.45f - Mathf.Abs(x);
            float notch = y - (-50f + (30f - Mathf.Abs(x) * 0.6f));
            return Mathf.Min(sides, notch);
        });

        /// <summary>White sprite whose alpha is the signed distance (positive inside), for a soft edge.</summary>
        static Sprite Make(int size, System.Func<float, float, float> inside, Vector4 border = default)
        {
            var texture = new Texture2D(size, size, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp };
            var pixels = new Color32[size * size];
            float half = (size - 1) * 0.5f;
            for (int y = 0; y < size; y++)
                for (int x = 0; x < size; x++)
                    pixels[y * size + x] = new Color32(255, 255, 255,
                        (byte)(255f * Mathf.Clamp01(inside(x - half, y - half) + 0.5f)));
            texture.SetPixels32(pixels);
            texture.Apply(false, true);
            return Sprite.Create(texture, new Rect(0f, 0f, size, size), new Vector2(0.5f, 0.5f), 100f, 0,
                SpriteMeshType.FullRect, border);
        }
    }
}

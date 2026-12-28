using System.Collections.Generic;
using Redline.Events;
using Redline.Racing;
using TMPro;
using UnityEngine;

namespace Redline.UI
{
    /// <summary>Names and distances floating over events, and the pointer to the next sprint checkpoint.</summary>
    public class WorldMarkers
    {
        const float NearFade = 30f, NearGone = 15f, FarFade = 450f, FarGone = 650f;
        const float EdgeMargin = 70f;
        const float LabelWidth = 250f, LabelHeight = 58f;

        class Marker
        {
            public Vector3 position;
            public string name;
            public RectTransform rect;
            public CanvasGroup group;
            public TextMeshProUGUI distance;
            public int shown = -1;
            public float range;
        }

        readonly EventManager events;
        readonly RectTransform area, pointer, pointerArrow;
        readonly TextMeshProUGUI pointerText;
        readonly List<Marker> markers = new List<Marker>();
        readonly List<Marker> visible = new List<Marker>();
        static readonly System.Comparison<Marker> Nearest = (a, b) => a.range.CompareTo(b.range);
        int pointerShown = -1;

        public WorldMarkers(RectTransform area, TMP_FontAsset font, EventManager events, RaceManager races = null)
        {
            this.area = area;
            this.events = events;
            foreach (SpeedTrap t in events.Traps) Add(font, t.data.title, t.transform.position + Vector3.up * 8.5f);
            foreach (DriftZone z in events.Zones)
            {
                Add(font, z.data.title + " drift", z.startGate.transform.position + Vector3.up * 8f);
                Add(font, z.data.title + " drift", z.endGate.transform.position + Vector3.up * 8f);
            }
            foreach (Sprint s in events.Sprints) Add(font, s.data.title + " sprint", s.startPoint.position + Vector3.up * 8f);
            if (races != null)
                for (int i = 0; i < races.Routes.Count; i++)
                    Add(font, races.Routes[i].title + " race", races.Markers[i].position + Vector3.up * 8f);

            pointer = UiKit.Centre("Pointer", area, 0f, 0f, 60f, 60f);
            pointerArrow = UiKit.Centre("Arrow", pointer, 0f, 0f, 56f, 56f);
            UiKit.Image(pointerArrow, UiKit.Arrow, UiKit.Red);
            pointerText = UiKit.Text(UiKit.Centre("Distance", pointer, 0f, -42f, 160f, 28f), font, 22f, UiKit.White);
            pointer.gameObject.SetActive(false);
        }

        void Add(TMP_FontAsset font, string name, Vector3 position)
        {
            var m = new Marker { name = name, position = position };
            m.rect = UiKit.Centre("Marker " + name, area, 0f, 0f, 300f, 54f);
            m.group = m.rect.gameObject.AddComponent<CanvasGroup>();
            UiKit.Image(UiKit.Centre("Back", m.rect, 0f, 0f, 250f, 54f), UiKit.Rounded, UiKit.Panel);
            UiKit.Text(UiKit.Centre("Name", m.rect, 0f, 11f, 250f, 26f), font, 18f, UiKit.White).text = name;
            m.distance = UiKit.Text(UiKit.Centre("Distance", m.rect, 0f, -13f, 250f, 22f), font, 16f, UiKit.Red);
            m.group.alpha = 0f;
            markers.Add(m);
        }

        /// <param name="covered">Screen area of a card or panel; labels that would show through it are hidden.</param>
        public void Tick(Camera camera, Vector3 carPosition, Rect covered)
        {
            bool racing = events.ActiveSprint != null || events.Suspended;
            visible.Clear();
            foreach (Marker m in markers)
            {
                float d = Vector3.Distance(carPosition, m.position);
                float alpha = racing ? 0f : Mathf.Clamp01((d - NearGone) / (NearFade - NearGone))
                    * Mathf.Clamp01((FarGone - d) / (FarGone - FarFade));
                if (alpha > 0f)
                {
                    Vector3 screen = camera.WorldToViewportPoint(m.position);
                    if (screen.z <= 0f) alpha = 0f;
                    else
                    {
                        m.rect.anchoredPosition = Local(screen);
                        m.range = d;
                        visible.Add(m);
                        int rounded = Mathf.RoundToInt(d / 5f) * 5;
                        if (rounded != m.shown) m.distance.SetText("{0} m", m.shown = rounded);
                    }
                }
                m.group.alpha = alpha;
            }
            Stack();
            if (covered.width > 0f)
                foreach (Marker m in visible)
                {
                    Vector2 size = new Vector2(LabelWidth, 54f) * area.lossyScale.x;
                    if (covered.Overlaps(new Rect((Vector2)m.rect.position - size * 0.5f, size))) m.group.alpha = 0f;
                }
            TickPointer(camera, carPosition);
        }

        /// <summary>Moves a label that would cover a nearer one up above it.</summary>
        void Stack()
        {
            visible.Sort(Nearest);
            for (int i = 1; i < visible.Count; i++)
            {
                Vector2 at = visible[i].rect.anchoredPosition;
                // A move can bring it onto another label, so look again until it is clear.
                for (int pass = 0; pass < i; pass++)
                {
                    bool moved = false;
                    for (int k = 0; k < i; k++)
                    {
                        Vector2 other = visible[k].rect.anchoredPosition;
                        if (Mathf.Abs(at.x - other.x) >= LabelWidth || Mathf.Abs(at.y - other.y) >= LabelHeight) continue;
                        at.y = other.y + LabelHeight;
                        moved = true;
                    }
                    if (!moved) break;
                }
                visible[i].rect.anchoredPosition = at;
            }
        }

        Vector2 Local(Vector3 viewport) =>
            new Vector2((viewport.x - 0.5f) * area.rect.width, (viewport.y - 0.5f) * area.rect.height);

        /// <summary>Screen rectangles of the labels shown now, for the tests.</summary>
        public IEnumerable<Rect> ShownLabels()
        {
            foreach (Marker m in markers)
                if (m.group.alpha > 0f)
                    yield return new Rect(m.rect.anchoredPosition - new Vector2(125f, 27f), new Vector2(250f, 54f));
        }

        /// <summary>Over the next gate when it is on screen, otherwise at the screen edge pointing to it.</summary>
        void TickPointer(Camera camera, Vector3 carPosition)
        {
            Sprint sprint = events.ActiveSprint;
            if (sprint == null)
            {
                if (pointer.gameObject.activeSelf) pointer.gameObject.SetActive(false);
                return;
            }
            pointer.gameObject.SetActive(true);
            Vector3 target = sprint.checkpoints[events.NextCheckpoint].transform.position + Vector3.up * 6f;
            Vector3 view = camera.WorldToViewportPoint(target);
            Vector2 half = area.rect.size * 0.5f - Vector2.one * EdgeMargin;
            Vector2 at = Local(view);
            bool visible = view.z > 0f && Mathf.Abs(at.x) < half.x && Mathf.Abs(at.y) < half.y;
            if (!visible)
            {
                Vector3 local = camera.transform.InverseTransformPoint(target);
                Vector2 way = new Vector2(local.x, local.z < 0f ? Mathf.Min(local.y, -Mathf.Abs(local.x)) : local.y).normalized;
                if (way == Vector2.zero) way = Vector2.down;
                at = way * Mathf.Min(half.x / Mathf.Max(0.01f, Mathf.Abs(way.x)), half.y / Mathf.Max(0.01f, Mathf.Abs(way.y)));
                pointerArrow.localEulerAngles = new Vector3(0f, 0f, Mathf.Atan2(way.y, way.x) * Mathf.Rad2Deg - 90f);
            }
            else pointerArrow.localEulerAngles = new Vector3(0f, 0f, 180f);
            pointer.anchoredPosition = at;
            int d = Mathf.RoundToInt(Vector3.Distance(carPosition, target) / 5f) * 5;
            if (d != pointerShown) pointerText.SetText("{0} m", pointerShown = d);
        }
    }
}

using System.Collections.Generic;
using Redline.Events;
using Redline.Police;
using Redline.Racing;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace Redline.UI
{
    /// <summary>Bottom left: the roads around the car, turning with it, with a north mark and event icons.</summary>
    public class Minimap
    {
        const int TextureSize = 1024;
        const float Radius = 130f;                // UI units
        const float MetresAcross = 420f;

        readonly RectTransform content, north;
        readonly List<RectTransform> icons = new List<RectTransform>();
        readonly float perMetre, worldSize;
        public readonly Texture2D Texture;

        readonly EventManager events;
        readonly RaceManager races;
        readonly List<Image> dots = new List<Image>();
        readonly PoliceManager police;
        readonly List<Image> policeDots = new List<Image>();
        bool iconsShown = true;
        /// <summary>Police dots showing now, for the tests.</summary>
        public int PoliceShown { get; private set; }
        /// <summary>Rival dots showing now, for the tests.</summary>
        public int DotsShown { get; private set; }

        public Minimap(Transform parent, TMP_FontAsset font, EventManager events, RaceManager races = null, PoliceManager police = null)
        {
            this.events = events;
            this.races = races;
            this.police = police;
            RoadMap map = events.Map;
            worldSize = map.worldSize;
            perMetre = 2f * Radius / MetresAcross;

            RectTransform root = UiKit.Rect("Minimap", parent, Vector2.zero, new Vector2(40f, 36f), new Vector2(2f * Radius, 2f * Radius));
            Image back = UiKit.Image(UiKit.Centre("Back", root, 0f, 0f, 2f * Radius, 2f * Radius), UiKit.Disc, UiKit.Panel);
            back.gameObject.AddComponent<Mask>().showMaskGraphic = true;

            content = UiKit.Centre("Content", back.transform, 0f, 0f, worldSize * perMetre, worldSize * perMetre);
            content.pivot = Vector2.zero;
            var roads = content.gameObject.AddComponent<RawImage>();
            roads.texture = Texture = Draw(map);
            roads.raycastTarget = false;

            foreach (SpeedTrap trap in events.Traps) Icon(trap.transform.position, EventKind.Trap);
            foreach (DriftZone zone in events.Zones) Icon(zone.startGate.transform.position, EventKind.Drift);
            foreach (Sprint sprint in events.Sprints) Icon(sprint.startPoint.position, EventKind.Sprint);
            if (races != null)
            {
                foreach (Transform marker in races.Markers) Flag(marker.position);
                for (int i = 0; i < 5; i++)
                {
                    RectTransform dot = UiKit.Rect("Rival", content, Vector2.zero, Vector2.zero, new Vector2(20f, 20f));
                    dot.pivot = new Vector2(0.5f, 0.5f);
                    UiKit.Image(dot, UiKit.Disc, new Color(0.02f, 0.02f, 0.03f));
                    dots.Add(UiKit.Image(UiKit.Centre("Fill", dot, 0f, 0f, 14f, 14f), UiKit.Disc, Color.white));
                    dot.gameObject.SetActive(false);
                }
            }

            for (int i = 0; police != null && i < police.Cars.Count; i++)
            {
                RectTransform dot = UiKit.Rect("Police", content, Vector2.zero, Vector2.zero, new Vector2(22f, 22f));
                dot.pivot = new Vector2(0.5f, 0.5f);
                UiKit.Image(dot, UiKit.Disc, UiKit.White);
                policeDots.Add(UiKit.Image(UiKit.Centre("Fill", dot, 0f, 0f, 14f, 14f), UiKit.Disc, Color.blue));
                dot.gameObject.SetActive(false);
            }

            // A dark arrow behind the white one outlines it against the roads.
            UiKit.Image(UiKit.Centre("CarEdge", root, 0f, 0f, 62f, 62f), UiKit.Arrow, new Color(0.02f, 0.02f, 0.03f));
            UiKit.Image(UiKit.Centre("Car", root, 0f, 0f, 46f, 46f), UiKit.Arrow, new Color(0.25f, 1f, 0.45f));
            north = UiKit.Centre("North", root, 0f, Radius, 30f, 30f);
            UiKit.Image(north, UiKit.Disc, UiKit.Red);
            UiKit.Text(UiKit.Centre("N", north, 0f, 0f, 30f, 30f), font, 20f, UiKit.White).text = "N";
        }

        void Icon(Vector3 world, EventKind kind)
        {
            RectTransform icon = UiKit.Rect("Icon", content, Vector2.zero, new Vector2(world.x, world.z) * perMetre, new Vector2(34f, 34f));
            icon.pivot = new Vector2(0.5f, 0.5f);
            UiKit.EventIcon(icon, kind);
            icons.Add(icon);
        }

        /// <summary>A race start: a small chequered square.</summary>
        void Flag(Vector3 world)
        {
            RectTransform icon = UiKit.Rect("RaceStart", content, Vector2.zero, new Vector2(world.x, world.z) * perMetre, new Vector2(24f, 24f));
            icon.pivot = new Vector2(0.5f, 0.5f);
            UiKit.Image(icon, null, new Color(0.02f, 0.02f, 0.03f));
            for (int i = 0; i < 4; i++)
                UiKit.Image(UiKit.Centre("Square", icon, i % 2 == 0 ? -5f : 5f, i < 2 ? 5f : -5f, 10f, 10f), null,
                    i == 0 || i == 3 ? UiKit.White : new Color(0.02f, 0.02f, 0.03f));
            icons.Add(icon);
        }

        void Rivals()
        {
            int used = 0;
            if (races.Active)
                foreach (Racer r in races.Racers)
                {
                    if (r.isPlayer || !r.active || used >= dots.Count) continue;
                    var dot = (RectTransform)dots[used].transform.parent;
                    Vector3 p = r.car.transform.position;
                    dot.anchoredPosition = new Vector2(p.x, p.z) * perMetre;
                    dots[used].color = r.colour;
                    if (!dot.gameObject.activeSelf) dot.gameObject.SetActive(true);
                    used++;
                }
            for (int i = used; i < dots.Count; i++)
                if (dots[i].transform.parent.gameObject.activeSelf) dots[i].transform.parent.gameObject.SetActive(false);
            DotsShown = used;
        }

        /// <summary>Police cars, blue, turning red with their lights.</summary>
        void Police()
        {
            int shown = 0;
            for (int i = 0; i < policeDots.Count; i++)
            {
                PoliceCar car = police.Cars[i];
                var dot = (RectTransform)policeDots[i].transform.parent;
                bool on = car != null && car.gameObject.activeSelf;
                if (dot.gameObject.activeSelf != on) dot.gameObject.SetActive(on);
                if (!on) continue;
                Vector3 p = car.transform.position;
                dot.anchoredPosition = new Vector2(p.x, p.z) * perMetre;
                policeDots[i].color = car.Lit == 1 ? UiKit.Red : new Color(0.1f, 0.35f, 1f);
                shown++;
            }
            PoliceShown = shown;
        }

        Texture2D Draw(RoadMap map)
        {
            var pixels = new Color32[TextureSize * TextureSize];
            float scale = TextureSize / map.worldSize;
            var colour = new Color32(235, 235, 235, 255);
            foreach (RoadMap.Road road in map.roads)
            {
                int segments = road.closed ? road.points.Length : road.points.Length - 1;
                float radius = Mathf.Max(2f, road.width * 0.5f * scale * 1.3f);
                for (int i = 0; i < segments; i++)
                {
                    Vector3 a = road.points[i] * scale, b = road.points[(i + 1) % road.points.Length] * scale;
                    int steps = Mathf.CeilToInt(Vector2.Distance(new Vector2(a.x, a.z), new Vector2(b.x, b.z))) + 1;
                    for (int k = 0; k <= steps; k++)
                    {
                        Vector3 p = Vector3.Lerp(a, b, k / (float)steps);
                        for (int y = (int)(p.z - radius); y <= p.z + radius; y++)
                            for (int x = (int)(p.x - radius); x <= p.x + radius; x++)
                                if (x >= 0 && y >= 0 && x < TextureSize && y < TextureSize
                                    && (x - p.x) * (x - p.x) + (y - p.z) * (y - p.z) <= radius * radius)
                                    pixels[y * TextureSize + x] = colour;
                    }
                }
            }
            var texture = new Texture2D(TextureSize, TextureSize, TextureFormat.RGBA32, true) { wrapMode = TextureWrapMode.Clamp };
            texture.SetPixels32(pixels);
            texture.Apply(true, true);
            return texture;
        }

        public void Tick(Transform car)
        {
            float yaw = car.eulerAngles.y;
            Quaternion turn = Quaternion.Euler(0f, 0f, yaw);
            content.localRotation = turn;
            content.anchoredPosition = -(Vector2)(turn * new Vector3(car.position.x * perMetre, car.position.z * perMetre, 0f));
            Quaternion upright = Quaternion.Euler(0f, 0f, -yaw);
            if (iconsShown == events.Suspended)   // other events' icons are hidden in a race
            {
                iconsShown = !events.Suspended;
                foreach (RectTransform icon in icons) icon.gameObject.SetActive(iconsShown);
            }
            foreach (RectTransform icon in icons) icon.localRotation = upright;
            if (races != null) Rivals();
            if (police != null) Police();
            north.anchoredPosition = turn * new Vector3(0f, Radius - 4f, 0f);
        }
    }
}

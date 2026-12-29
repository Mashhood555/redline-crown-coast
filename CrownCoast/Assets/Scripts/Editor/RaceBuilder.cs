using System.Collections.Generic;
using System.IO;
using System.Linq;
using Redline.Events;
using Redline.Racing;
using Redline.UI;
using Redline.Vehicle;
using Redline.World;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;

namespace Redline.EditorTools
{
    /// <summary>
    /// REDLINE/Build Races: bakes the route assets (centreline, racing line, checkpoints), places the start markers
    /// and each route's barriers under "Races" and wires the HUD and menu. Safe to re-run; run after Build Events.
    /// </summary>
    public static class RaceBuilder
    {
        const string RootName = "Races";
        const string DataDir = "Assets/Settings/Races";
        const string MaterialDir = "Assets/Materials/Events";
        const float Spacing = 4f;
        const float CornerRadius = 11f;
        const float EdgeMargin = 1.7f;          // racing line to asphalt edge
        const float CornerOffset = 3.6f;        // and no further than this inside a junction corner
        const float CheckpointSpacing = 250f;

        class Path
        {
            public readonly List<Vector3> points = new List<Vector3>();
            public readonly List<float> half = new List<float>();
            public readonly List<bool> corner = new List<bool>();

            public void Add(Vector3 p, float halfWidth, bool isCorner = false)
            {
                if (points.Count > 0 && WorldLayout.Flat(points[points.Count - 1], p) < 0.5f) return;
                points.Add(p);
                half.Add(halfWidth);
                corner.Add(isCorner);
            }
        }

        static RoadMap map;

        [MenuItem("REDLINE/Build Races")]
        public static void Build()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode) { Debug.LogError("[Races] Edit Mode only."); return; }
            Scene scene = SceneManager.GetActiveScene();
            if (scene.path != CrownCoastGenerator.ScenePath)
            {
                if (scene.isDirty) { Debug.LogError("[Races] Save the open scene first."); return; }
                scene = EditorSceneManager.OpenScene(CrownCoastGenerator.ScenePath, OpenSceneMode.Single);
            }
            map = AssetDatabase.LoadAssetAtPath<RoadMap>("Assets/Settings/Events/RoadMap.asset");
            var rivalPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(RivalCarSetup.PrefabPath);
            EventManager events = null;
            Hud hud = null;
            GameMenu menu = null;
            VehicleCamera follow = null;
            foreach (GameObject root in scene.GetRootGameObjects())
            {
                if (root.name == RootName) { Object.DestroyImmediate(root); continue; }
                if (events == null) events = root.GetComponentInChildren<EventManager>();
                if (hud == null) hud = root.GetComponentInChildren<Hud>();
                if (menu == null) menu = root.GetComponentInChildren<GameMenu>();
                if (follow == null) follow = root.GetComponentInChildren<VehicleCamera>();
            }
            if (map == null || rivalPrefab == null || events == null || hud == null || menu == null || follow == null)
            {
                Debug.LogError("[Races] Run Build Events and Setup Rival Car first.");
                return;
            }
            if (!AssetDatabase.IsValidFolder(DataDir)) AssetDatabase.CreateFolder("Assets/Settings", "Races");

            RaceRouteData[] routes = { CrownLoop(), CityCircuit(), MountainRaid() };
            var top = new GameObject(RootName).transform;
            var manager = new GameObject("RaceManager").AddComponent<RaceManager>();
            manager.transform.SetParent(top, false);
            var objects = new Object[routes.Length];
            var markers = new Object[routes.Length];
            WorldLayout layout = WorldLayout.Parse(File.ReadAllText(WorldLayout.JsonPath));
            for (int i = 0; i < routes.Length; i++)
            {
                markers[i] = Marker(top, routes[i]);
                objects[i] = Barriers(top, routes[i], layout);
            }

            Set(manager, "car", events.Car);
            Set(manager, "input", events.Input);
            Set(manager, "events", events);
            Set(manager, "view", follow.GetComponent<Camera>());
            Set(manager, "rivalPrefab", rivalPrefab.GetComponent<RivalCar>());
            SetArray(manager, "routes", routes);
            SetArray(manager, "routeObjects", objects);
            SetArray(manager, "markers", markers);
            Set(hud, "races", manager);
            Set(menu, "races", manager);

            var so = new SerializedObject(follow);
            so.FindProperty("collisionMask").intValue = ~(1 << 2);   // rivals must not push the chase camera
            so.ApplyModifiedPropertiesWithoutUndo();

            EditorSceneManager.MarkSceneDirty(scene);
            EditorSceneManager.SaveScene(scene);
            AssetDatabase.SaveAssets();
            // The races were rebuilt, so the drift events have to be wired to them again.
            if (GameObject.Find(ActivityBuilder.RootName) != null) ActivityBuilder.Build();
            Debug.Log("[Races] Built: " + string.Join(", ", routes.Select(r => $"{r.title} {r.lapLength:F0} m x{r.laps}")));
        }

        // ---------------------------------------------------------------- routes

        static RoadMap.Road Road(string name) => map.roads.First(r => r.name == name);

        static int ClosestIndex(Vector3[] p, Vector3 q)
        {
            int best = 0;
            for (int i = 1; i < p.Length; i++)
                if (WorldLayout.Flat(p[i], q) < WorldLayout.Flat(p[best], q)) best = i;
            return best;
        }

        /// <summary>The part of a road from one place to another, in driving order.</summary>
        static List<Vector3> Section(string name, Vector3 from, Vector3 to)
        {
            Vector3[] p = Road(name).points;
            int a = ClosestIndex(p, from), b = ClosestIndex(p, to), step = b >= a ? 1 : -1;
            var points = new List<Vector3>();
            for (int i = a; i != b; i += step) points.Add(p[i]);
            points.Add(p[b]);
            return points;
        }

        static Vector3 Ground(float x, float z) => new Vector3(x, 0f, z);

        /// <summary>Joins road sections, rounding each corner where the direction changes.</summary>
        static Path Join(params (List<Vector3> points, float half)[] sections)
        {
            var path = new Path();
            var trimmed = sections.Select(s => new List<Vector3>(s.points)).ToArray();
            for (int k = 0; k + 1 < sections.Length; k++)
            {
                List<Vector3> a = trimmed[k], b = trimmed[k + 1];
                Vector3 into = Heading(a[a.Count - 1], a, -1), outOf = -Heading(b[0], b, 1);
                float angle = Vector3.Angle(into, outOf);
                if (angle < 20f) continue;
                Vector3 corner = a[a.Count - 1];
                float reach = Mathf.Min(CornerRadius * Mathf.Tan(Mathf.Min(angle, 120f) * 0.5f * Mathf.Deg2Rad), 25f);
                while (a.Count > 2 && WorldLayout.Flat(a[a.Count - 1], corner) < reach) a.RemoveAt(a.Count - 1);
                while (b.Count > 2 && WorldLayout.Flat(b[0], corner) < reach) b.RemoveAt(0);
                Vector3 start = a[a.Count - 1], end = b[0];
                for (int i = 1; i < 8; i++)
                {
                    float t = i / 8f;
                    a.Add(Vector3.Lerp(Vector3.Lerp(start, corner, t), Vector3.Lerp(corner, end, t), t));
                }
            }
            for (int k = 0; k < sections.Length; k++)
                for (int i = 0; i < trimmed[k].Count; i++)
                    path.Add(trimmed[k][i], sections[k].half);
            return path;
        }

        /// <summary>Direction from a point about 12 m into a section (step -1 from its end, +1 from its start) to it.</summary>
        static Vector3 Heading(Vector3 at, List<Vector3> points, int step)
        {
            int i = step < 0 ? points.Count - 1 : 0;
            while (i + step >= 0 && i + step < points.Count && WorldLayout.Flat(points[i], at) < 12f) i += step;
            Vector3 v = at - points[i];
            v.y = 0f;
            return v.normalized;
        }

        static RaceRouteData CrownLoop()
        {
            const float start = 7200f;
            var path = new Path();
            for (float s = 0f; s < map.Length - 1f; s += 4f) path.Add(map.At(start + s), map.Loop.width * 0.5f);
            return Bake("loop", "Crown Loop", path, true, 1, true, 0f, 0f);
        }

        static RaceRouteData CityCircuit()
        {
            const string south = "City Street 430", east = "Avenue 1600", north = "City North Street", west = "Avenue 1000";
            var path = Join(
                (Section(south, Ground(1340, 430), Ground(1600, 430)), 6f),
                (Section(east, Ground(1600, 430), Ground(1600, 830)), 6f),
                (Section(north, Ground(1600, 830), Ground(1000, 830)), 6f),
                (Section(west, Ground(1000, 830), Ground(1000, 430)), 6f),
                (Section(south, Ground(1000, 430), Ground(1340, 430)), 6f));
            return Bake("city", "City Circuit", path, true, 3, true, 0f, 0f);
        }

        static RaceRouteData MountainRaid()
        {
            const float runIn = 60f, runOut = 260f, finishS = 5945f;
            Vector3[] valley = Road("Valley Road").points;
            Vector3 foot = valley[0], summit = valley[valley.Length - 1];
            float summitS = map.Nearest(summit, map.Length * 0.5f, map.Length * 0.5f);
            var onLoop = new List<Vector3>();
            for (float s = summitS; s <= finishS + runOut; s += 4f) onLoop.Add(map.At(s));
            var path = Join(
                (Section("City North Street", Ground(1350 - runIn, 830), foot), 6f),
                (valley.ToList(), 6f),
                (onLoop, map.Loop.width * 0.5f));
            float total = 0f;
            for (int i = 1; i < path.points.Count; i++) total += WorldLayout.Flat(path.points[i], path.points[i - 1]);
            return Bake("mountain", "Mountain Raid", path, false, 1, false, runIn, total - runIn - runOut);
        }

        static RaceRouteData Bake(string id, string title, Path path, bool closed, int laps, bool elimination,
                                  float startS, float lapLength)
        {
            string file = $"{DataDir}/race_{id}.asset";
            var data = AssetDatabase.LoadAssetAtPath<RaceRouteData>(file);
            if (data == null)
            {
                data = ScriptableObject.CreateInstance<RaceRouteData>();
                AssetDatabase.CreateAsset(data, file);
            }

            // Even spacing along the joined path.
            int n = path.points.Count;
            var along = new float[n + 1];
            for (int i = 1; i <= n; i++) along[i] = along[i - 1] + WorldLayout.Flat(path.points[i % n], path.points[i - 1]);
            float length = closed ? along[n] : along[n - 1];
            int count = Mathf.RoundToInt(length / Spacing);
            float spacing = length / count;
            if (!closed) count++;
            var centre = new Vector3[count];
            var half = new float[count];
            var limit = new float[count];
            for (int k = 0, i = 0; k < count; k++)
            {
                float s = Mathf.Min(k * spacing, length);
                while (i < (closed ? n - 1 : n - 2) && along[i + 1] < s) i++;
                float t = Mathf.InverseLerp(along[i], along[i + 1], s);
                centre[k] = Vector3.Lerp(path.points[i], path.points[(i + 1) % n], t);
                half[k] = Mathf.Min(path.half[i], path.half[(i + 1) % n]);
                limit[k] = half[k] - EdgeMargin;
            }
            // Inside a junction corner there is pavement beyond the asphalt: keep the line nearer the centre.
            for (int k = 0; k < count; k++)
            {
                Vector3 before = centre[Index(k - 4, count, closed)], after = centre[Index(k + 4, count, closed)];
                Vector3 a = centre[k] - before, b = after - centre[k];
                a.y = b.y = 0f;
                if (half[k] < 7f && Vector3.Angle(a, b) > 40f) limit[k] = Mathf.Min(limit[k], CornerOffset);
            }

            data.id = id;
            data.title = title;
            data.closed = closed;
            data.laps = laps;
            data.allowsElimination = elimination;
            data.spacing = spacing;
            data.centre = centre;
            data.halfWidth = half;
            data.line = RacingLine(centre, limit, closed);
            data.startS = startS;
            data.lapLength = closed ? length : lapLength;
            int gates = Mathf.Max(1, Mathf.RoundToInt(data.lapLength / CheckpointSpacing));
            data.checkpoints = Enumerable.Range(1, gates).Select(g => data.lapLength * g / gates).ToArray();
            Verify(data);
            EditorUtility.SetDirty(data);
            return data;
        }

        static int Index(int i, int n, bool closed) => closed ? ((i % n) + n) % n : Mathf.Clamp(i, 0, n - 1);

        /// <summary>
        /// Sideways offsets that straighten the path within the road: each point is pulled toward the middle of
        /// its neighbours, first with far neighbours and then with near ones.
        /// </summary>
        static float[] RacingLine(Vector3[] centre, float[] limit, bool closed)
        {
            int n = centre.Length;
            var right = new Vector3[n];
            for (int i = 0; i < n; i++)
            {
                Vector3 f = centre[Index(i + 1, n, closed)] - centre[Index(i - 1, n, closed)];
                f.y = 0f;
                f.Normalize();
                right[i] = new Vector3(f.z, 0f, -f.x);
            }
            var offset = new float[n];
            foreach (int reach in new[] { 12, 8, 5, 3, 2, 1 })
                for (int pass = 0; pass < 120; pass++)
                    for (int i = 0; i < n; i++)
                    {
                        if (!closed && (i - reach < 0 || i + reach >= n)) continue;
                        int a = Index(i - reach, n, closed), b = Index(i + reach, n, closed);
                        Vector3 middle = 0.5f * (centre[a] + right[a] * offset[a] + centre[b] + right[b] * offset[b]);
                        Vector3 move = middle - (centre[i] + right[i] * offset[i]);
                        offset[i] = Mathf.Clamp(offset[i] + 0.6f * (move.x * right[i].x + move.z * right[i].z), -limit[i], limit[i]);
                    }
            return offset;
        }

        static void Verify(RaceRouteData data)
        {
            int n = data.centre.Length, segments = data.closed ? n : n - 1;
            float longest = 0f, sharpest = 0f, offRoad = 0f, lineOff = 0f;
            for (int i = 0; i < segments; i++)
            {
                Vector3 a = data.centre[i], b = data.centre[(i + 1) % n];
                longest = Mathf.Max(longest, WorldLayout.Flat(a, b));
                if (i + 2 < n || data.closed)
                {
                    Vector3 u = b - a, v = data.centre[(i + 2) % n] - b;
                    u.y = v.y = 0f;
                    sharpest = Mathf.Max(sharpest, Vector3.Angle(u, v));
                }
                offRoad = Mathf.Max(offRoad, map.OffRoad(a));
                lineOff = Mathf.Max(lineOff, map.OffRoad(data.Point(i * data.spacing, data.line[i])));
            }
            string report = $"{data.title}: {data.lapLength:F0} m, {data.checkpoints.Length} checkpoints, longest step {longest:F2} m, " +
                            $"sharpest bend {sharpest:F0} deg per point, centre off road {offRoad:F1} m, line off road {lineOff:F1} m";
            if (longest > data.spacing + 1f || sharpest > 40f || offRoad > 3f || lineOff > 0.5f)
                Debug.LogError("[Races] Route check failed. " + report);
            else Debug.Log("[Races] " + report);
        }

        // ---------------------------------------------------------------- scene objects

        static Transform Marker(Transform top, RaceRouteData route)
        {
            var root = new GameObject("Start " + route.title).transform;
            root.SetParent(top, false);
            root.SetPositionAndRotation(route.At(route.startS), Quaternion.LookRotation(route.Direction(route.startS)));
            float half = route.HalfWidthAt(route.startS) + 1.8f;
            Material dark = Lit("EventDark"), white = Lit("EventWhite");
            foreach (float side in new[] { -1f, 1f })
                Box(root, "Post", new Vector3(side * half, 2f, 0f), new Vector3(0.3f, 9.4f, 0.3f), dark, true);
            int squares = Mathf.RoundToInt(half * 2f / 0.6f);
            float width = half * 2f / squares;
            for (int i = 0; i < squares; i++)
                for (int row = 0; row < 2; row++)
                    Box(root, "Flag", new Vector3(-half + width * (i + 0.5f), 6.1f + row * 0.4f, 0f),
                        new Vector3(width, 0.4f, 0.2f), (i + row) % 2 == 0 ? white : dark, false);
            return root;
        }

        /// <summary>Barriers with arrows across every road the route does not take where it turns at a junction.</summary>
        static GameObject Barriers(Transform top, RaceRouteData route, WorldLayout layout)
        {
            var root = new GameObject("Barriers " + route.title).transform;
            root.SetParent(top, false);
            var done = new List<Vector3>();
            foreach (WorldLayout.Junction junction in layout.junctions)
            {
                var at = new Vector3(junction.x, junction.y, junction.z);
                if (done.Any(d => WorldLayout.Flat(d, at) < 2f)) continue;
                float s = route.NearestAnywhere(at, out float lateral);
                if (Mathf.Abs(lateral) > 14f || (!route.closed && (s < 20f || s > route.Length - 20f))) continue;
                Vector3 into = route.Direction(s - 30f), outOf = route.Direction(s + 30f);
                if (Vector3.Angle(into, outOf) < 45f) continue;
                done.Add(at);

                var roads = layout.junctions.Where(j => WorldLayout.Flat(new Vector3(j.x, 0f, j.z), at) < 2f)
                    .SelectMany(j => j.roads).Distinct();
                var blocked = new List<Vector3>();
                foreach (int r in roads)
                    foreach (int step in new[] { -1, 1 })
                    {
                        RoadMap.Road road = map.roads[r];
                        int n = road.points.Length, i = ClosestIndex(road.points, at);
                        float gone = 0f;
                        while (gone < 30f && (road.closed || (i + step >= 0 && i + step < n)))
                        {
                            int next = ((i + step) % n + n) % n;
                            gone += WorldLayout.Flat(road.points[i], road.points[next]);
                            i = next;
                        }
                        if (gone < 20f) continue;
                        Vector3 way = road.points[i] - at;
                        way.y = 0f;
                        way.Normalize();
                        route.NearestAnywhere(road.points[i], out float off);
                        if (Mathf.Abs(off) < 10f || blocked.Any(b => Vector3.Angle(b, way) < 30f)) continue;
                        blocked.Add(way);
                        Barrier(root, at + way * (junction.radius + 2f), way, road.width, outOf);
                    }
            }
            Debug.Log($"[Races] {route.title}: {root.childCount} roads barred at {done.Count} turns");
            return root.gameObject;
        }

        static void Barrier(Transform top, Vector3 at, Vector3 away, float width, Vector3 turnTo)
        {
            var root = new GameObject("Barrier").transform;
            root.SetParent(top, false);
            Vector3 p = at;
            p.y = map.roads[0].points[0].y;
            if (Physics.Raycast(at + Vector3.up * 30f, Vector3.down, out RaycastHit hit, 80f, ~(1 << 2), QueryTriggerInteraction.Ignore))
                p.y = hit.point.y;
            else p.y = at.y;
            root.SetPositionAndRotation(p, Quaternion.LookRotation(away));
            Material red = Lit("EventRed"), white = Lit("EventWhite"), dark = Lit("EventDark");
            int blocks = Mathf.CeilToInt((width + 1f) / 1.2f);
            float each = (width + 1f) / blocks;
            for (int i = 0; i < blocks; i++)
                Box(root, "Block", new Vector3(-(width + 1f) * 0.5f + each * (i + 0.5f), 0.45f, 0f), new Vector3(each, 0.9f, 0.5f),
                    i % 2 == 0 ? red : white, false);
            var collider = root.gameObject.AddComponent<BoxCollider>();
            collider.center = new Vector3(0f, 0.6f, 0f);
            collider.size = new Vector3(width + 1f, 1.2f, 0.5f);

            // Arrow board: chevrons pointing the way the route goes, as seen from the junction.
            float side = Vector3.Dot(turnTo, root.right) >= 0f ? 1f : -1f;
            Box(root, "Board", new Vector3(0f, 2.1f, 0.4f), new Vector3(4.2f, 1.3f, 0.1f), dark, false);
            for (int c = -1; c <= 1; c++)
                foreach (float half in new[] { -1f, 1f })
                {
                    Transform bar = Box(root, "Chevron", new Vector3(c * 1.2f, 2.1f + half * 0.25f, 0.3f),
                        new Vector3(0.75f, 0.2f, 0.06f), white, false);
                    bar.localRotation = Quaternion.Euler(0f, 0f, -side * half * 40f);
                }
        }

        static Material Lit(string name) => AssetDatabase.LoadAssetAtPath<Material>($"{MaterialDir}/{name}.mat");

        static Transform Box(Transform parent, string name, Vector3 position, Vector3 size, Material material, bool collider)
        {
            GameObject box = GameObject.CreatePrimitive(PrimitiveType.Cube);
            box.name = name;
            if (!collider) Object.DestroyImmediate(box.GetComponent<Collider>());
            box.transform.SetParent(parent, false);
            box.transform.localPosition = position;
            box.transform.localScale = size;
            box.GetComponent<MeshRenderer>().sharedMaterial = material;
            return box.transform;
        }

        static void Set(Object target, string field, Object value)
        {
            var so = new SerializedObject(target);
            so.FindProperty(field).objectReferenceValue = value;
            so.ApplyModifiedPropertiesWithoutUndo();
        }

        static void SetArray(Object target, string field, Object[] values)
        {
            var so = new SerializedObject(target);
            SerializedProperty array = so.FindProperty(field);
            array.arraySize = values.Length;
            for (int i = 0; i < values.Length; i++) array.GetArrayElementAtIndex(i).objectReferenceValue = values[i];
            so.ApplyModifiedPropertiesWithoutUndo();
        }
    }
}

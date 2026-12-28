using System;
using System.IO;
using Redline.Events;
using Redline.UI;
using Redline.Vehicle;
using Redline.World;
using TMPro;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;

namespace Redline.EditorTools
{
    /// <summary>
    /// REDLINE/Build Events: places the speed traps, drift zones, sprints and HUD under "Events". Safe to re-run;
    /// the data assets are only created if missing, so tuned star scores and medal times are kept.
    /// </summary>
    public static class EventBuilder
    {
        const string RootName = "Events";
        const string DataDir = "Assets/Settings/Events";
        const string MaterialDir = "Assets/Materials/Events";
        const string SoundDir = "Assets/Audio/UI";
        const string FontPath = "Assets/TextMesh Pro/Resources/Fonts & Materials/LiberationSans SDF.asset";
        const string AudioConfigPath = "Assets/Settings/Vehicles/PlayerCarAudioConfig.asset";
        const float PostClearance = 1.8f;          // metres from any asphalt edge: outside the shoulder
        const float CheckpointSpacing = 350f;
        const float EdgePostSpacing = 30f;

        static RoadMap map;
        static Material white, red, dark, orange, glow;

        [MenuItem("REDLINE/Build Events")]
        public static void Build()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode)
            {
                Debug.LogError("[Events] Build in Edit Mode only.");
                return;
            }
            Scene scene = SceneManager.GetActiveScene();
            if (scene.path != CrownCoastGenerator.ScenePath)
            {
                if (scene.isDirty) { Debug.LogError("[Events] Save the open scene first."); return; }
                scene = EditorSceneManager.OpenScene(CrownCoastGenerator.ScenePath, OpenSceneMode.Single);
            }
            var font = AssetDatabase.LoadAssetAtPath<TMP_FontAsset>(FontPath);
            if (font == null)
            {
                Debug.LogError("[Events] Import TMP Essential Resources first (Window > TextMeshPro).");
                return;
            }
            VehicleController car = null;
            Camera view = null;
            foreach (GameObject root in scene.GetRootGameObjects())
            {
                if (root.name == RootName) { Object.DestroyImmediate(root); continue; }
                if (car == null) car = root.GetComponentInChildren<VehicleController>();
                foreach (Camera c in root.GetComponentsInChildren<Camera>())
                    if (c.CompareTag("MainCamera")) view = c;
            }
            if (car == null || view == null) { Debug.LogError("[Events] Run REDLINE/Build Crown Coast first."); return; }

            Folder(DataDir);
            Folder(MaterialDir);
            Folder(SoundDir);
            map = BakeRoads();
            white = Lit("EventWhite", new Color(0.92f, 0.92f, 0.9f), Color.black);
            red = Lit("EventRed", new Color(0.8f, 0.05f, 0.07f), Color.black);
            dark = Lit("EventDark", new Color(0.06f, 0.065f, 0.075f), Color.black);
            orange = Lit("EventOrange", new Color(1f, 0.45f, 0.02f), new Color(0.35f, 0.12f, 0f));
            glow = Lit("EventBeacon", new Color(1f, 0.1f, 0.1f), new Color(1.4f, 0.08f, 0.08f));

            var top = new GameObject(RootName).transform;
            SpeedTrap[] traps =
            {
                Trap(top, "trap_highway", "Highway Blast", 548f, 200f, 240f, 280f),
                Trap(top, "trap_waterfront", "Waterfront Flash", 7025f, 160f, 200f, 250f),
                Trap(top, "trap_west", "West Road", 4781f, 150f, 190f, 230f),
            };
            DriftZone[] zones =
            {
                Zone(top, "drift_hairpin", "Hairpin Climb", 1480f, 2340f),
                Zone(top, "drift_serpentine", "Serpentine", 3060f, 3990f),
            };
            Sprint[] sprints =
            {
                Race(top, "sprint_summit", "Coast to Summit", 7377f, 2670f),
                Race(top, "sprint_harbour", "Harbour Run", 2800f, 5945f),
            };

            var sounds = Child(top, "UiSounds", Vector3.zero).gameObject.AddComponent<UiSounds>();
            Set(sounds, "volumeSource", AssetDatabase.LoadAssetAtPath<VehicleAudioConfig>(AudioConfigPath));
            SetArray(sounds, "clips", UiSoundMaker.Build(SoundDir));

            var manager = Child(top, "EventManager", Vector3.zero).gameObject.AddComponent<EventManager>();
            Set(manager, "car", car);
            Set(manager, "input", car.GetComponent<VehicleInput>());
            Set(manager, "map", map);
            SetArray(manager, "traps", traps);
            SetArray(manager, "zones", zones);
            SetArray(manager, "sprints", sprints);

            var hud = Child(top, "HUD", Vector3.zero).gameObject.AddComponent<Hud>();
            Set(hud, "events", manager);
            Set(hud, "view", view);
            Set(hud, "font", font);
            Set(hud, "sounds", sounds);

            var menu = Child(top, "Menu", Vector3.zero).gameObject.AddComponent<GameMenu>();
            Set(menu, "events", manager);
            Set(menu, "hud", hud);
            Set(menu, "view", view);
            Set(menu, "font", font);
            Set(menu, "credits", CopyCredits());

            EditorSceneManager.MarkSceneDirty(scene);
            EditorSceneManager.SaveScene(scene);
            AssetDatabase.SaveAssets();
            // The HUD and menu were rebuilt, so the races have to be wired to them again.
            if (GameObject.Find("Races") != null) RaceBuilder.Build();
            Debug.Log($"[Events] Built: {traps.Length} traps, {zones.Length} drift zones, {sprints.Length} sprints, loop {map.Length:F1} m.");
        }

        /// <summary>A player build cannot read the file at the repository root, so the menu shows a copy.</summary>
        public static TextAsset CopyCredits()
        {
            const string path = "Assets/Settings/Credits.md";
            File.Copy(Path.Combine(Application.dataPath, "../../ASSET_CREDITS.md"), path, true);
            AssetDatabase.ImportAsset(path);
            return AssetDatabase.LoadAssetAtPath<TextAsset>(path);
        }

        // ---------------------------------------------------------------- data

        static RoadMap BakeRoads()
        {
            WorldLayout layout = WorldLayout.Parse(File.ReadAllText(WorldLayout.JsonPath));
            var asset = Asset<RoadMap>("RoadMap", out _);
            asset.worldSize = layout.size;
            asset.roads = new RoadMap.Road[layout.roads.Length];
            for (int r = 0; r < layout.roads.Length; r++)
            {
                WorldLayout.Road road = layout.roads[r];
                var points = new Vector3[road.P.Length];
                for (int i = 0; i < points.Length; i++)
                    points[i] = new Vector3(road.P[i].x, layout.SurfaceHeight(r, road.P[i], road.P[i].y), road.P[i].z);
                asset.roads[r] = new RoadMap.Road { name = road.name, width = road.width, closed = road.closed, points = points };
                if (road.name == "Crown Loop") asset.loop = r;
            }
            EditorUtility.SetDirty(asset);
            return asset;
        }

        static T Asset<T>(string name, out bool created) where T : ScriptableObject
        {
            string path = $"{DataDir}/{name}.asset";
            var asset = AssetDatabase.LoadAssetAtPath<T>(path);
            created = asset == null;
            if (created)
            {
                asset = ScriptableObject.CreateInstance<T>();
                AssetDatabase.CreateAsset(asset, path);
            }
            return asset;
        }

        // ---------------------------------------------------------------- events

        static SpeedTrap Trap(Transform top, string id, string title, float s, float one, float two, float three)
        {
            var data = Asset<SpeedTrapData>(id, out bool created);
            data.id = id;
            data.title = title;
            data.s = s;
            if (created) data.stars = new[] { one, two, three };
            EditorUtility.SetDirty(data);

            EventGate gate = Gate(top, "SpeedTrap " + title, s);
            Gantry(gate, dark, white);
            Box(gate.transform, "Camera", new Vector3(0f, 5.65f, 0f), new Vector3(0.9f, 0.55f, 0.7f), dark, false);
            Box(gate.transform, "LensA", new Vector3(0f, 5.65f, 0.38f), new Vector3(0.3f, 0.3f, 0.08f), orange, false);
            Box(gate.transform, "LensB", new Vector3(0f, 5.65f, -0.38f), new Vector3(0.3f, 0.3f, 0.08f), orange, false);
            var trap = gate.gameObject.AddComponent<SpeedTrap>();
            trap.data = data;
            trap.gate = gate;
            return trap;
        }

        static DriftZone Zone(Transform top, string id, string title, float sStart, float sEnd)
        {
            var data = Asset<DriftZoneData>(id, out _);
            data.id = id;
            data.title = title;
            data.sStart = sStart;
            data.sEnd = sEnd;
            EditorUtility.SetDirty(data);

            Transform root = Child(top, "DriftZone " + title, map.At(sStart));
            var zone = root.gameObject.AddComponent<DriftZone>();
            zone.data = data;
            zone.startGate = Gate(root, "Start", sStart);
            zone.endGate = Gate(root, "Finish", sEnd);
            Gantry(zone.startGate, orange, orange);
            Gantry(zone.endGate, orange, orange);

            Transform posts = Child(root, "EdgePosts", map.At(sStart));
            int i = 0;
            for (float s = sStart + EdgePostSpacing; s < sEnd - 5f; s += EdgePostSpacing, i++)
                foreach (float side in new[] { -1f, 1f })
                {
                    Vector3 p = Beside(s, side);
                    // No collider: they mark the zone and must not end a drift.
                    Box(posts, "Post", posts.InverseTransformPoint(p + Vector3.up * -0.4f), new Vector3(0.16f, 2.6f, 0.16f),
                        i % 2 == 0 ? orange : white, false);
                }
            return zone;
        }

        static Sprint Race(Transform top, string id, string title, float sStart, float sEnd)
        {
            var data = Asset<SprintData>(id, out _);
            data.id = id;
            data.title = title;
            data.sStart = sStart;
            data.sEnd = sEnd;
            EditorUtility.SetDirty(data);

            float length = Mathf.Repeat(sEnd - sStart, map.Length);
            int count = Mathf.Max(1, Mathf.RoundToInt(length / CheckpointSpacing));

            Transform root = Child(top, "Sprint " + title, map.At(sStart));
            var sprint = root.gameObject.AddComponent<Sprint>();
            sprint.data = data;
            EventGate line = Gate(root, "StartLine", sStart);
            Gantry(line, white, red);
            sprint.startPoint = Child(root, "StartPoint", map.At(sStart - 3.5f) + Vector3.up * 0.05f);
            sprint.startPoint.rotation = Quaternion.LookRotation(map.Direction(sStart - 3.5f));

            sprint.checkpoints = new EventGate[count];
            sprint.checkpointDistances = new float[count];
            sprint.beacons = new GameObject[count];
            for (int i = 0; i < count; i++)
            {
                float distance = length * (i + 1) / count;
                EventGate gate = Gate(root, i == count - 1 ? "Finish" : "Checkpoint " + (i + 1), sStart + distance);
                if (i == count - 1) Gantry(gate, white, red);
                else
                    foreach (float side in new[] { -1f, 1f })
                        Post(gate.transform, gate.transform.InverseTransformPoint(Beside(sStart + distance, side)), 3.2f, red);
                Transform beacon = Child(gate.transform, "Beacon", gate.transform.position);
                beacon.rotation = gate.transform.rotation;
                foreach (float side in new[] { -1f, 1f })
                {
                    Vector3 at = gate.transform.InverseTransformPoint(Beside(sStart + distance, side));
                    Box(beacon, "Pole", at + Vector3.up * 16f, new Vector3(0.22f, 22f, 0.22f), glow, false);
                }
                beacon.gameObject.SetActive(false);
                sprint.checkpoints[i] = gate;
                sprint.checkpointDistances[i] = distance;
                sprint.beacons[i] = beacon.gameObject;
            }
            return sprint;
        }

        // ---------------------------------------------------------------- shapes

        static EventGate Gate(Transform parent, string name, float s)
        {
            Transform t = Child(parent, name, map.At(s));
            t.rotation = Quaternion.LookRotation(map.Direction(s));
            var gate = t.gameObject.AddComponent<EventGate>();
            gate.halfWidth = map.Loop.width * 0.5f + 2f;
            return gate;
        }

        /// <summary>A point beside the loop, clear of the shoulder of every road. side is -1 left, +1 right.</summary>
        static Vector3 Beside(float s, float side)
        {
            Vector3 centre = map.At(s), forward = map.Direction(s);
            Vector3 right = new Vector3(forward.z, 0f, -forward.x) * side;
            float out_ = map.Loop.width * 0.5f + PostClearance;
            Vector3 p = centre + right * out_;
            for (int i = 0; i < 40 && map.OffRoad(p) < PostClearance - 0.2f; i++) p = centre + right * (out_ += 0.5f);
            return p;
        }

        /// <summary>Two posts outside the shoulders and a slim beam over the road.</summary>
        static void Gantry(EventGate gate, Material post, Material beam)
        {
            float s = map.Nearest(gate.transform.position, map.Length * 0.5f, map.Length * 0.5f);
            Vector3 left = gate.transform.InverseTransformPoint(Beside(s, -1f));
            Vector3 right = gate.transform.InverseTransformPoint(Beside(s, 1f));
            Post(gate.transform, left, 6.4f, post);
            Post(gate.transform, right, 6.4f, post);
            Box(gate.transform, "Beam", new Vector3((left.x + right.x) * 0.5f, 6.25f, 0f),
                new Vector3(right.x - left.x + 0.3f, 0.35f, 0.3f), beam, false);
        }

        /// <summary>A post from below the road (so it meets falling ground) to the given height, with a collider.</summary>
        static void Post(Transform parent, Vector3 foot, float height, Material material) =>
            Box(parent, "Post", new Vector3(foot.x, foot.y + (height - 3f) * 0.5f, foot.z), new Vector3(0.3f, height + 3f, 0.3f),
                material, true);

        static void Box(Transform parent, string name, Vector3 position, Vector3 size, Material material, bool collider)
        {
            GameObject box = GameObject.CreatePrimitive(PrimitiveType.Cube);
            box.name = name;
            if (!collider) Object.DestroyImmediate(box.GetComponent<Collider>());
            box.transform.SetParent(parent, false);
            box.transform.localPosition = position;
            box.transform.localScale = size;
            box.GetComponent<MeshRenderer>().sharedMaterial = material;
        }

        static Transform Child(Transform parent, string name, Vector3 position)
        {
            var t = new GameObject(name).transform;
            t.SetParent(parent, false);
            t.position = position;
            return t;
        }

        static Material Lit(string name, Color colour, Color emission)
        {
            string path = $"{MaterialDir}/{name}.mat";
            var material = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (material == null)
            {
                material = new Material(Shader.Find("Universal Render Pipeline/Lit")) { enableInstancing = true };
                AssetDatabase.CreateAsset(material, path);
            }
            material.SetColor("_BaseColor", colour);
            material.SetFloat("_Smoothness", 0.25f);
            if (emission != Color.black)
            {
                material.SetColor("_EmissionColor", emission);
                material.globalIlluminationFlags = MaterialGlobalIlluminationFlags.None;
                material.EnableKeyword("_EMISSION");
            }
            EditorUtility.SetDirty(material);
            return material;
        }

        static void Folder(string path)
        {
            if (AssetDatabase.IsValidFolder(path)) return;
            string parent = Path.GetDirectoryName(path).Replace('\\', '/');
            Folder(parent);
            AssetDatabase.CreateFolder(parent, Path.GetFileName(path));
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

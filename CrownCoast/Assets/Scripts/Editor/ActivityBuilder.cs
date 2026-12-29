using System.Linq;
using Redline.Events;
using Redline.Police;
using Redline.Vehicle;
using Redline.Racing;
using Redline.UI;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;

namespace Redline.EditorTools
{
    /// <summary>
    /// REDLINE/Build Drift and Police: the drift event data, and their managers under "Activities", wired to the HUD
    /// and menu. Safe to re-run; run after Build Races. Tuned scores in the data assets are kept.
    /// </summary>
    public static class ActivityBuilder
    {
        public const string RootName = "Activities";
        const string DataDir = "Assets/Settings/Drift";
        const float MountainFrom = 2708f, MountainTo = 5945f, RunIn = 60f, RunOut = 120f, Spacing = 4f;

        [MenuItem("REDLINE/Build Drift and Police")]
        public static void Build()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode) { Debug.LogError("[Activities] Edit Mode only."); return; }
            Scene scene = SceneManager.GetActiveScene();
            if (scene.path != CrownCoastGenerator.ScenePath)
            {
                if (scene.isDirty) { Debug.LogError("[Activities] Save the open scene first."); return; }
                scene = EditorSceneManager.OpenScene(CrownCoastGenerator.ScenePath, OpenSceneMode.Single);
            }
            EventManager events = null;
            RaceManager races = null;
            Hud hud = null;
            GameMenu menu = null;
            foreach (GameObject root in scene.GetRootGameObjects())
            {
                if (root.name == RootName) { Object.DestroyImmediate(root); continue; }
                if (events == null) events = root.GetComponentInChildren<EventManager>();
                if (races == null) races = root.GetComponentInChildren<RaceManager>();
                if (hud == null) hud = root.GetComponentInChildren<Hud>();
                if (menu == null) menu = root.GetComponentInChildren<GameMenu>();
            }
            var map = AssetDatabase.LoadAssetAtPath<RoadMap>("Assets/Settings/Events/RoadMap.asset");
            var city = AssetDatabase.LoadAssetAtPath<RaceRouteData>("Assets/Settings/Races/race_city.asset");
            if (map == null || city == null || events == null || races == null || hud == null || menu == null)
            {
                Debug.LogError("[Activities] Run Build Events and Build Races first.");
                return;
            }
            if (!AssetDatabase.IsValidFolder(DataDir)) AssetDatabase.CreateFolder("Assets/Settings", "Drift");

            var top = new GameObject(RootName).transform;
            var drift = Child<DriftEventManager>(top, "DriftEventManager");
            DriftEventData[] list =
            {
                Data("city", "City Circuit", city, 1),
                Data("mountain", "Mountain Descent", Descent(map), -1),
            };
            Set(drift, "events", events);
            Set(drift, "races", races);
            SetArray(drift, "list", list);
            Set(hud, "drift", drift);
            Set(menu, "drift", drift);

            var police = Child<PoliceManager>(top, "PoliceManager");
            Set(police, "events", events);
            Set(police, "races", races);
            Set(police, "drift", drift);
            Set(police, "view", MainCamera(scene));
            Set(police, "prefab", PoliceCarPrefab());
            Set(hud, "police", police);
            Set(menu, "police", police);

            EditorSceneManager.MarkSceneDirty(scene);
            EditorSceneManager.SaveScene(scene);
            AssetDatabase.SaveAssets();
            DriftSetup.Build();
            Debug.Log($"[Activities] Built: descent {list[1].route.lapLength:F0} m, city {city.lapLength:F0} m");
        }

        static Camera MainCamera(Scene scene)
        {
            foreach (GameObject root in scene.GetRootGameObjects())
                foreach (Camera c in root.GetComponentsInChildren<Camera>())
                    if (c.CompareTag("MainCamera")) return c;
            return null;
        }

        // ---------------------------------------------------------------- the police car

        const string PoliceMaterials = "Assets/Materials/Vehicles/Aventador";
        public const string PolicePrefabPath = "Assets/Prefabs/Vehicles/PoliceCar.prefab";

        /// <summary>A variant of the rival car: light bar, dark body, blue doors, siren and a police driver.</summary>
        static PoliceCar PoliceCarPrefab()
        {
            Material paint = Material("RL_Car_Paint"), doorPaint = Material("RL_Car_Paint_Door");
            Material body = Material("RL_Police_Base");
            Material door = AssetDatabase.LoadAssetAtPath<Material>($"{PoliceMaterials}/RL_Police_Door.mat");
            if (door == null)
            {
                door = new Material(paint) { name = "RL_Police_Door" };
                AssetDatabase.CreateAsset(door, $"{PoliceMaterials}/RL_Police_Door.mat");
            }
            door.SetColor("_BaseColor", new Color(0.02f, 0.12f, 0.65f));
            EditorUtility.SetDirty(door);

            var rivalAsset = AssetDatabase.LoadAssetAtPath<GameObject>(RivalCarSetup.PrefabPath);
            var root = (GameObject)PrefabUtility.InstantiatePrefab(rivalAsset);
            root.name = "PoliceCar";
            foreach (Renderer renderer in root.GetComponentsInChildren<Renderer>(true))
            {
                Material[] materials = renderer.sharedMaterials;
                if (renderer.name == "PoliceBar") continue;
                for (int m = 0; m < materials.Length; m++)
                    materials[m] = materials[m] == paint ? body : materials[m] == doorPaint ? door : materials[m];
                renderer.sharedMaterials = materials;
            }
            Transform bar = root.transform.Find("Model/PoliceBar");
            bar.gameObject.SetActive(true);
            var barRenderer = bar.GetComponentInChildren<Renderer>(true);
            var group = root.GetComponent<LODGroup>();
            LOD[] levels = group.GetLODs();
            for (int i = 0; i < levels.Length; i++) levels[i].renderers = levels[i].renderers.Append(barRenderer).ToArray();
            group.SetLODs(levels);

            var rival = root.GetComponent<RivalCar>();
            rival.driver.enabled = false;

            var siren = new GameObject("Siren") { layer = root.layer };
            siren.transform.SetParent(root.transform, false);
            siren.transform.localPosition = new Vector3(0f, 1.2f, 0f);
            var source = siren.AddComponent<AudioSource>();
            source.clip = AssetDatabase.LoadAssetAtPath<AudioClip>("Assets/Audio/Police/siren_wail.wav");
            if (source.clip == null) Debug.LogError("[Police] Run Tools/Audio/generate_siren.py first.");
            source.playOnAwake = false;
            source.loop = true;
            source.volume = 0.5f;
            source.priority = 100;
            source.spatialBlend = 1f;
            source.dopplerLevel = 0.6f;
            source.rolloffMode = AudioRolloffMode.Linear;
            source.minDistance = 8f;
            source.maxDistance = 260f;

            var police = root.AddComponent<PoliceCar>();
            var driver = root.AddComponent<PoliceDriver>();
            police.car = rival.car;
            police.input = rival.input;
            police.driver = driver;
            Set(driver, "car", rival.car);
            Set(driver, "input", rival.input);
            Set(police, "bar", barRenderer);
            Set(police, "siren", source);
            var so = new SerializedObject(police);
            so.FindProperty("redSlot").intValue = System.Array.IndexOf(barRenderer.sharedMaterials, Material("RL_Police_Red"));
            so.FindProperty("blueSlot").intValue = System.Array.IndexOf(barRenderer.sharedMaterials, Material("RL_Police_Blue"));
            so.ApplyModifiedPropertiesWithoutUndo();

            GameObject saved = PrefabUtility.SaveAsPrefabAsset(root, PolicePrefabPath);
            Object.DestroyImmediate(root);
            return saved.GetComponent<PoliceCar>();
        }

        static Material Material(string name) => AssetDatabase.LoadAssetAtPath<Material>($"{PoliceMaterials}/{name}.mat");

        /// <summary>The stretch of the Crown Loop from the summit side down, as an open route.</summary>
        static RaceRouteData Descent(RoadMap map)
        {
            var data = Asset<RaceRouteData>("drift_route_mountain", out _);
            float total = RunIn + (MountainTo - MountainFrom) + RunOut;
            int count = Mathf.RoundToInt(total / Spacing) + 1;
            float spacing = total / (count - 1);
            data.id = "drift_mountain";
            data.title = "Mountain Descent";
            data.closed = false;
            data.laps = 1;
            data.spacing = spacing;
            data.startS = RunIn;
            data.lapLength = MountainTo - MountainFrom;
            data.centre = new Vector3[count];
            data.halfWidth = new float[count];
            data.line = new float[count];
            data.checkpoints = new[] { data.lapLength };
            for (int i = 0; i < count; i++)
            {
                data.centre[i] = map.At(MountainFrom - RunIn + i * spacing);
                data.halfWidth[i] = map.Loop.width * 0.5f;
            }
            EditorUtility.SetDirty(data);
            return data;
        }

        static DriftEventData Data(string id, string title, RaceRouteData route, int barriers)
        {
            var data = Asset<DriftEventData>("drift_event_" + id, out _);
            data.id = id;
            data.title = title;
            data.route = route;
            data.barriers = barriers;
            EditorUtility.SetDirty(data);
            return data;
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

        static T Child<T>(Transform parent, string name) where T : Component
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            return go.AddComponent<T>();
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

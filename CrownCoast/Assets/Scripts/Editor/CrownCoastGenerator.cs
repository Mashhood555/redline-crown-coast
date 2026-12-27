using System.IO;
using Redline.Vehicle;
using Redline.World;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Redline.EditorTools
{
    /// <summary>
    /// REDLINE/Build Crown Coast: builds Assets/Scenes/CrownCoast.unity from the data in Assets/World/Data.
    /// Everything it makes sits under the "Generated" root and in Assets/World/Generated; both are replaced on a re-run.
    /// </summary>
    public static partial class CrownCoastGenerator
    {
        public const string ScenePath = "Assets/Scenes/CrownCoast.unity";
        const string OutputDir = "Assets/World/Generated";
        const string HeightPath = "Assets/World/Data/crown_coast_height.raw";
        const string PrefabPath = "Assets/Prefabs/Vehicles/PlayerCar.prefab";
        const string RootName = "Generated";

        static WorldLayout layout;

        [MenuItem("REDLINE/Build Crown Coast")]
        public static void Build()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode)
            {
                Debug.LogError("[CrownCoast] Build in Edit Mode only.");
                return;
            }
            if (!OpenScene()) return;

            Scene scene = SceneManager.GetActiveScene();
            foreach (GameObject existing in scene.GetRootGameObjects())
                if (existing.name == RootName) Object.DestroyImmediate(existing);
            RemoveDressing();   // its trees and grass live in the terrain data that is about to be replaced

            AssetDatabase.DeleteAsset(OutputDir);
            AssetDatabase.CreateFolder("Assets/World", "Generated");

            layout = WorldLayout.Parse(File.ReadAllText(WorldLayout.JsonPath));
            if (layout.Repairs.Length > 0) Debug.Log("[CrownCoast] Repaired road data: " + layout.Repairs);
            CreateMaterials();

            Transform root = Group(RootName, null);
            Terrain terrain = BuildTerrain(Group("Terrain", root));
            BuildRoads(Group("Roads", root), Group("Markings", root));
            BuildBridge(Group("Bridge", root), terrain);
            BuildSafety(Group("Safety", root), terrain);
            BuildSea(Group("Sea", root), terrain);
            BuildSky(Group("Lighting", root));
            BuildCar(root);
            if (WorldKitImporter.LoadPrefab("Tower_A") != null) BuildDressing(terrain);

            EditorSceneManager.MarkSceneDirty(scene);
            EditorSceneManager.SaveScene(scene, ScenePath);
            AssetDatabase.SaveAssets();
            Debug.Log("[CrownCoast] Built " + ScenePath);
            EventBuilder.Build();   // the events hold references to the new car and camera
        }

        static bool OpenScene()
        {
            Scene active = SceneManager.GetActiveScene();
            if (active.path == ScenePath) return true;
            if (active.isDirty)
            {
                Debug.LogError($"[CrownCoast] Save or discard changes in '{active.name}' before building.");
                return false;
            }
            if (File.Exists(ScenePath)) EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
            else EditorSceneManager.SaveScene(EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single), ScenePath);
            return true;
        }

        static void BuildCar(Transform root)
        {
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(PrefabPath);
            var car = (GameObject)PrefabUtility.InstantiatePrefab(prefab, root);
            WorldLayout.Spawn s = layout.spawn;
            car.transform.SetPositionAndRotation(new Vector3(s.x, s.y + 0.02f, s.z), Quaternion.Euler(0f, s.yaw, 0f));

            Transform cameras = Group("Cameras", root);
            VehicleRigSetup.SetupCameraRig(car, cameras);   // same camera, blur and audio wiring as VehicleTest
            cameras.Find("VehicleCamera").GetComponent<Camera>().farClipPlane = 3000f;

            var recovery = Group("FallRecovery", root).gameObject.AddComponent<FallRecovery>();
            var points = new System.Collections.Generic.List<Vector3>();
            var directions = new System.Collections.Generic.List<Vector3>();
            for (int r = 0; r < layout.roads.Length; r++)
            {
                Vector3[] p = layout.roads[r].P;
                int n = p.Length;
                bool closed = layout.roads[r].closed;
                for (int i = 0; i < n; i++)
                {
                    Vector3 ahead = p[closed ? (i + 1) % n : Mathf.Min(i + 1, n - 1)] - p[closed ? (i - 1 + n) % n : Mathf.Max(i - 1, 0)];
                    points.Add(new Vector3(p[i].x, layout.SurfaceHeight(r, p[i], p[i].y), p[i].z));
                    directions.Add(Vector3.ProjectOnPlane(ahead, Vector3.up).normalized);
                }
            }
            var so = new SerializedObject(recovery);
            so.FindProperty("vehicle").objectReferenceValue = car.GetComponent<VehicleController>();
            SetVectors(so.FindProperty("points"), points);
            SetVectors(so.FindProperty("directions"), directions);
            so.ApplyModifiedPropertiesWithoutUndo();
        }

        static void SetVectors(SerializedProperty array, System.Collections.Generic.List<Vector3> values)
        {
            array.arraySize = values.Count;
            for (int i = 0; i < values.Count; i++) array.GetArrayElementAtIndex(i).vector3Value = values[i];
        }

        static Transform Group(string name, Transform parent)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            return go.transform;
        }
    }
}

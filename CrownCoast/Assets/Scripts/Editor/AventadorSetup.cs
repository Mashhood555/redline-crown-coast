#if UNITY_EDITOR
using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;

namespace Redline.EditorTools
{
    /// <summary>
    /// One-shot, re-runnable setup for the Aventador sports car:
    /// FBX import settings, URP/Lit materials, PlayerCar prefab and placement in VehicleTest.
    /// Safe to run repeatedly: existing assets are updated in place, never duplicated.
    /// </summary>
    public static class AventadorSetup
    {
        const string FbxPath = "Assets/Models/Vehicles/Aventador/Aventador.fbx";
        const string MatFolder = "Assets/Materials/Vehicles/Aventador";
        const string PrefabFolder = "Assets/Prefabs/Vehicles";
        const string PrefabPath = PrefabFolder + "/PlayerCar.prefab";
        const string ScenePath = "Assets/Scenes/VehicleTest.unity";

        enum Kind { Opaque, Emissive, Transparent }

        // name, linear colour, metallic, smoothness, kind, alpha / emission intensity, cull both
        struct Spec
        {
            public string name; public float r, g, b, metallic, smooth; public Kind kind; public float extra; public bool doubleSided;
            public Spec(string n, float r, float g, float b, float m, float s, Kind k = Kind.Opaque, float extra = 1f)
            { name = n; this.r = r; this.g = g; this.b = b; metallic = m; smooth = s; kind = k; this.extra = extra; doubleSided = k == Kind.Transparent; }
        }

        static readonly Spec[] Specs =
        {
            new Spec("RL_Car_Paint",        0.48f, 0.02f, 0.01f, 0.50f, 0.75f),
            new Spec("RL_Gloss_Black",      0.01f, 0.01f, 0.01f, 0f,    0.85f),
            new Spec("RL_Matte_Black",      0.02f, 0.02f, 0.02f, 0f,    0.25f),
            new Spec("RL_Grille",           0.02f, 0.02f, 0.02f, 0.6f,  0.55f),
            new Spec("RL_Chrome",           0.75f, 0.75f, 0.75f, 1f,    0.88f),
            new Spec("RL_Tyre",             0.01f, 0.01f, 0.01f, 0f,    0.08f),
            new Spec("RL_Rim",              0.30f, 0.31f, 0.33f, 0.9f,  0.70f),
            new Spec("RL_Brake_Disc",       0.16f, 0.16f, 0.16f, 0.64f, 0.67f),
            new Spec("RL_Caliper",          0.80f, 0.30f, 0.02f, 0.3f,  0.65f),
            new Spec("RL_Interior_Black",   0.02f, 0.02f, 0.02f, 0f,    0.35f),
            new Spec("RL_Interior_Fabric",  0.03f, 0.03f, 0.03f, 0f,    0.10f),
            new Spec("RL_Interior_Red",     0.45f, 0.01f, 0.01f, 0f,    0.60f),
            new Spec("RL_Light_Housing",    0.05f, 0.05f, 0.05f, 0.5f,  0.65f),
            new Spec("RL_Screen",           0.10f, 0.25f, 0.40f, 0f,    0.80f, Kind.Emissive, 1f),
            new Spec("RL_Light_Front",      1.00f, 0.97f, 0.90f, 0f,    0.70f, Kind.Emissive, 2f),
            new Spec("RL_Light_Rear",       0.80f, 0.01f, 0.01f, 0f,    0.70f, Kind.Emissive, 1f),
            new Spec("RL_Glass",            0.03f, 0.03f, 0.03f, 0f,    0.95f, Kind.Transparent, 0.3f),
            new Spec("RL_Light_Lens",       0.80f, 0.80f, 0.80f, 0f,    0.95f, Kind.Transparent, 0.3f),
            new Spec("RL_Light_Lens_Rear",  0.70f, 0.01f, 0.01f, 0f,    0.95f, Kind.Transparent, 0.6f),
        };

        [MenuItem("REDLINE/Setup Aventador")]
        public static void Run()
        {
            ConfigureImporter(out var materials);
            BuildPrefab();
            PlaceInScene();
            AssetDatabase.SaveAssets();
            Debug.Log("[AventadorSetup] Done.");
        }

        // ---------------------------------------------------------------- materials + import

        static void EnsureFolder(string path)
        {
            if (AssetDatabase.IsValidFolder(path)) return;
            var parent = Path.GetDirectoryName(path).Replace('\\', '/');
            EnsureFolder(parent);
            AssetDatabase.CreateFolder(parent, Path.GetFileName(path));
        }

        static Material CreateOrUpdateMaterial(Spec s)
        {
            EnsureFolder(MatFolder);
            string path = $"{MatFolder}/{s.name}.mat";
            var mat = AssetDatabase.LoadAssetAtPath<Material>(path);
            var shader = Shader.Find("Universal Render Pipeline/Lit");
            if (mat == null)
            {
                mat = new Material(shader) { name = s.name };
                AssetDatabase.CreateAsset(mat, path);
            }
            else mat.shader = shader;

            var linear = new Color(s.r, s.g, s.b);
            var baseCol = linear.gamma;
            baseCol.a = s.kind == Kind.Transparent ? s.extra : 1f;

            mat.SetFloat("_WorkflowMode", 1f); // metallic
            mat.SetColor("_BaseColor", baseCol);
            mat.SetFloat("_Metallic", s.metallic);
            mat.SetFloat("_Smoothness", s.smooth);
            mat.SetFloat("_Cull", s.doubleSided ? (float)CullMode.Off : (float)CullMode.Back);

            if (s.kind == Kind.Emissive)
            {
                mat.EnableKeyword("_EMISSION");
                mat.SetColor("_EmissionColor", linear * s.extra);
                mat.globalIlluminationFlags = MaterialGlobalIlluminationFlags.BakedEmissive;
            }
            else
            {
                mat.DisableKeyword("_EMISSION");
                mat.SetColor("_EmissionColor", Color.black);
            }

            if (s.kind == Kind.Transparent)
            {
                mat.SetFloat("_Surface", 1f);
                mat.SetFloat("_Blend", 0f); // alpha
                mat.SetFloat("_SrcBlend", (float)BlendMode.SrcAlpha);
                mat.SetFloat("_DstBlend", (float)BlendMode.OneMinusSrcAlpha);
                mat.SetFloat("_SrcBlendAlpha", (float)BlendMode.One);
                mat.SetFloat("_DstBlendAlpha", (float)BlendMode.OneMinusSrcAlpha);
                mat.SetFloat("_ZWrite", 0f);
                mat.SetOverrideTag("RenderType", "Transparent");
                mat.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
                mat.DisableKeyword("_ALPHAPREMULTIPLY_ON");
                mat.SetShaderPassEnabled("DepthOnly", false);
                mat.SetShaderPassEnabled("ShadowCaster", false);
                mat.renderQueue = (int)RenderQueue.Transparent;
            }
            else
            {
                mat.SetFloat("_Surface", 0f);
                mat.SetFloat("_SrcBlend", (float)BlendMode.One);
                mat.SetFloat("_DstBlend", (float)BlendMode.Zero);
                mat.SetFloat("_SrcBlendAlpha", (float)BlendMode.One);
                mat.SetFloat("_DstBlendAlpha", (float)BlendMode.Zero);
                mat.SetFloat("_ZWrite", 1f);
                mat.SetOverrideTag("RenderType", "Opaque");
                mat.DisableKeyword("_SURFACE_TYPE_TRANSPARENT");
                mat.SetShaderPassEnabled("DepthOnly", true);
                mat.SetShaderPassEnabled("ShadowCaster", true);
                mat.renderQueue = -1; // shader default (Geometry)
            }
            EditorUtility.SetDirty(mat);
            return mat;
        }

        static void ConfigureImporter(out Material[] mats)
        {
            mats = new Material[Specs.Length];
            for (int i = 0; i < Specs.Length; i++) mats[i] = CreateOrUpdateMaterial(Specs[i]);
            AssetDatabase.SaveAssets();

            var imp = (ModelImporter)AssetImporter.GetAtPath(FbxPath);
            imp.globalScale = 1f;
            imp.useFileScale = true;
            imp.bakeAxisConversion = false;
            imp.importCameras = false;
            imp.importLights = false;
            imp.importAnimation = false;
            imp.animationType = ModelImporterAnimationType.None;
            imp.addCollider = false;
            imp.generateSecondaryUV = false;
            imp.isReadable = false;
            imp.meshCompression = ModelImporterMeshCompression.Off;
            imp.importNormals = ModelImporterNormals.Import;
            imp.importTangents = ModelImporterTangents.CalculateMikk;

            // Remap embedded materials by name to the .mat assets.
            for (int i = 0; i < Specs.Length; i++)
                imp.AddRemap(new AssetImporter.SourceAssetIdentifier(typeof(Material), Specs[i].name), mats[i]);

            imp.SaveAndReimport();
        }

        // ---------------------------------------------------------------- prefab

        static void BuildPrefab()
        {
            EnsureFolder(PrefabFolder);
            var fbx = AssetDatabase.LoadAssetAtPath<GameObject>(FbxPath);

            var root = new GameObject("PlayerCar");
            var model = (GameObject)PrefabUtility.InstantiatePrefab(fbx);
            model.name = "Model";
            model.transform.SetParent(root.transform, false);
            model.transform.localPosition = Vector3.zero;
            model.transform.localRotation = Quaternion.identity;
            model.transform.localScale = Vector3.one;

            var colliders = new GameObject("Colliders");
            colliders.transform.SetParent(root.transform, false);
            AddBox(colliders.transform, "Chassis", new Vector3(0f, 0.445f, 0.09f), new Vector3(1.90f, 0.55f, 4.60f));
            AddBox(colliders.transform, "Cabin", new Vector3(0f, 0.90f, -0.15f), new Vector3(1.30f, 0.40f, 2.00f));

            // SaveAsPrefabAsset overwrites in place when the file exists, keeping the GUID.
            PrefabUtility.SaveAsPrefabAsset(root, PrefabPath);
            Object.DestroyImmediate(root);
        }

        static void AddBox(Transform parent, string name, Vector3 center, Vector3 size)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            var box = go.AddComponent<BoxCollider>();
            box.center = center;
            box.size = size;
        }

        // ---------------------------------------------------------------- scene

        static void PlaceInScene()
        {
            var scene = SceneManager.GetActiveScene();
            if (scene.path != ScenePath) scene = EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);

            Transform spawn = null;
            foreach (var r in scene.GetRootGameObjects())
            {
                var t = r.name == "VehicleSpawn" ? r.transform : r.transform.Find("VehicleSpawn");
                if (t != null) { spawn = t; break; }
            }
            if (spawn == null) { Debug.LogError("[AventadorSetup] VehicleSpawn not found in scene."); return; }

            // Remove earlier instances so re-running never duplicates.
            foreach (var r in scene.GetRootGameObjects())
                if (r.name == "PlayerCar") Object.DestroyImmediate(r);

            // Find the road surface under the spawn point (root origin = ground level).
            Vector3 origin = spawn.position + Vector3.up * 10f;
            Vector3 pos = spawn.position;
            if (Physics.Raycast(origin, Vector3.down, out var hit, 50f, ~0, QueryTriggerInteraction.Ignore))
                pos = hit.point;
            else
                Debug.LogWarning("[AventadorSetup] No ground found under VehicleSpawn; using its own position.");

            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(PrefabPath);
            var inst = (GameObject)PrefabUtility.InstantiatePrefab(prefab, scene);
            inst.transform.SetPositionAndRotation(pos, spawn.rotation);

            EditorSceneManager.MarkSceneDirty(scene);
            EditorSceneManager.SaveScene(scene);
        }
    }
}
#endif

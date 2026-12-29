using System.IO;
using Redline.Events;
using Redline.Racing;
using Redline.Vehicle;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;

namespace Redline.EditorTools
{
    /// <summary>
    /// REDLINE/Build Drift Cars: the drift rivals' vehicle config, tyre smoke for the player and rival prefabs, the
    /// DriftRivalCar prefab, the driver data assets and their wiring. Safe to re-run; trained genes are kept.
    /// </summary>
    public static class DriftSetup
    {
        public const string PrefabPath = "Assets/Prefabs/Vehicles/DriftRivalCar.prefab";
        public const string ConfigPath = "Assets/Settings/Vehicles/DriftRivalConfig.asset";
        const string DataDir = "Assets/Settings/Drift";
        const string SmokeTexturePath = "Assets/Textures/Vehicles/SmokePuff.png";
        const string SmokeMaterialPath = "Assets/Materials/Vehicles/TyreSmoke.mat";

        [MenuItem("REDLINE/Build Drift Cars")]
        public static void Build()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode) { Debug.LogError("[Drift] Edit Mode only."); return; }
            Scene scene = SceneManager.GetActiveScene();
            if (scene.path != CrownCoastGenerator.ScenePath)
            {
                if (scene.isDirty) { Debug.LogError("[Drift] Save the open scene first."); return; }
                scene = EditorSceneManager.OpenScene(CrownCoastGenerator.ScenePath, OpenSceneMode.Single);
            }
            VehicleConfig config = Config();
            Material smoke = SmokeMaterial();
            AddSmoke("Assets/Prefabs/Vehicles/PlayerCar.prefab", smoke);
            AddSmoke(RivalCarSetup.PrefabPath, smoke);
            GameObject prefab = Prefab(config);

            DriftEventManager manager = null;
            foreach (GameObject root in scene.GetRootGameObjects())
                if (manager == null) manager = root.GetComponentInChildren<DriftEventManager>();
            if (manager == null) { Debug.LogError("[Drift] Run Build Drift and Police first."); return; }
            var so = new SerializedObject(manager);
            so.FindProperty("rivalPrefab").objectReferenceValue = prefab.GetComponent<RivalCar>();
            so.ApplyModifiedPropertiesWithoutUndo();
            foreach (DriftEventData data in manager.Events)
            {
                data.drivers = Drivers(data.id);
                EditorUtility.SetDirty(data);
            }
            EditorSceneManager.MarkSceneDirty(scene);
            EditorSceneManager.SaveScene(scene);
            AssetDatabase.SaveAssets();
            Debug.Log("[Drift] Cars, smoke and driver data ready.");
        }

        static DriftDriverData Drivers(string id)
        {
            string path = $"{DataDir}/drift_drivers_{id}.asset";
            var data = AssetDatabase.LoadAssetAtPath<DriftDriverData>(path);
            if (data != null) return data;
            data = ScriptableObject.CreateInstance<DriftDriverData>();
            AssetDatabase.CreateAsset(data, path);
            return data;
        }

        /// <summary>A copy of the rivals' car that is easier to hold sideways. The player's car is not changed.</summary>
        static VehicleConfig Config()
        {
            var config = AssetDatabase.LoadAssetAtPath<VehicleConfig>(ConfigPath);
            if (config == null)
            {
                AssetDatabase.CopyAsset("Assets/Settings/Vehicles/RivalCarConfig.asset", ConfigPath);
                config = AssetDatabase.LoadAssetAtPath<VehicleConfig>(ConfigPath);
                config.name = "DriftRivalConfig";
            }
            config.rearSidewaysFriction = new FrictionSettings(0.25f, 1.0f, 0.70f, 0.82f, 1.55f);
            config.frontSidewaysFriction = new FrictionSettings(0.22f, 1.0f, 0.60f, 0.85f, 1.80f);
            config.maxSteerAngle = 44f;
            config.minSteerAngle = 15f;
            // Both assists stand back during a drift; in grip driving they stop lift-off and braking spins.
            config.tractionControlStrength = 0.8f;
            config.stabilityStrength = 0.9f;
            config.brakeStabilityGain = 22000f;
            config.handbrakeRearGrip = 0.45f;
            config.countersteerGain = 0.5f;
            config.countersteerMax = 18f;
            config.driftEnterAngle = 12f;
            config.driftExitAngle = 8f;
            config.driftHoldRearGrip = 0.76f;
            config.driftTargetAngle = 30f;
            config.driftSteerRange = 15f;
            config.driftYawGain = 380f;
            config.driftYawDamping = 90f;
            config.driftYawMaxTorque = 9000f;
            config.spinDampStartAngle = 45f;
            config.spinDampFullAngle = 70f;
            config.spinDampGain = 9000f;
            config.spinDampMaxTorque = 12000f;
            EditorUtility.SetDirty(config);
            return config;
        }

        static Material SmokeMaterial()
        {
            if (!File.Exists(SmokeTexturePath))
            {
                Directory.CreateDirectory(Path.GetDirectoryName(SmokeTexturePath));
                const int Size = 64;
                var texture = new Texture2D(Size, Size, TextureFormat.RGBA32, false);
                for (int y = 0; y < Size; y++)
                    for (int x = 0; x < Size; x++)
                    {
                        float dx = (x + 0.5f) / Size * 2f - 1f, dy = (y + 0.5f) / Size * 2f - 1f;
                        float edge = Mathf.Clamp01(1f - Mathf.Sqrt(dx * dx + dy * dy));
                        float noise = 0.65f + 0.35f * Mathf.PerlinNoise(x * 0.14f, y * 0.14f);
                        texture.SetPixel(x, y, new Color(1f, 1f, 1f, Mathf.SmoothStep(0f, 1f, edge * 1.4f) * noise));
                    }
                File.WriteAllBytes(SmokeTexturePath, texture.EncodeToPNG());
                Object.DestroyImmediate(texture);
                AssetDatabase.ImportAsset(SmokeTexturePath);
                var importer = (TextureImporter)AssetImporter.GetAtPath(SmokeTexturePath);
                importer.alphaIsTransparency = true;
                importer.wrapMode = TextureWrapMode.Clamp;
                importer.maxTextureSize = 64;
                importer.SaveAndReimport();
            }
            var material = AssetDatabase.LoadAssetAtPath<Material>(SmokeMaterialPath);
            if (material != null) return material;
            material = new Material(Shader.Find("Universal Render Pipeline/Particles/Unlit")) { name = "TyreSmoke" };
            material.SetTexture("_BaseMap", AssetDatabase.LoadAssetAtPath<Texture2D>(SmokeTexturePath));
            material.SetColor("_BaseColor", Color.white);
            material.SetFloat("_Surface", 1f);
            material.SetFloat("_Blend", 0f);
            material.SetFloat("_SrcBlend", (float)UnityEngine.Rendering.BlendMode.SrcAlpha);
            material.SetFloat("_DstBlend", (float)UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha);
            material.SetFloat("_SrcBlendAlpha", (float)UnityEngine.Rendering.BlendMode.One);
            material.SetFloat("_DstBlendAlpha", (float)UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha);
            material.SetFloat("_ZWrite", 0f);
            material.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
            material.SetOverrideTag("RenderType", "Transparent");
            material.renderQueue = (int)UnityEngine.Rendering.RenderQueue.Transparent;
            AssetDatabase.CreateAsset(material, SmokeMaterialPath);
            return material;
        }

        static void AddSmoke(string path, Material material)
        {
            GameObject root = PrefabUtility.LoadPrefabContents(path);
            Transform child = root.transform.Find("TyreSmoke");
            if (child == null)
            {
                child = new GameObject("TyreSmoke").transform;
                child.SetParent(root.transform, false);
                child.gameObject.AddComponent<ParticleSystem>();
            }
            child.gameObject.layer = root.layer;
            var particles = child.GetComponent<ParticleSystem>();
            ParticleSystem.MainModule main = particles.main;
            main.loop = true;
            main.playOnAwake = true;
            main.simulationSpace = ParticleSystemSimulationSpace.World;
            main.maxParticles = 160;
            main.startLifetime = new ParticleSystem.MinMaxCurve(1.3f, 2.1f);
            main.startSize = new ParticleSystem.MinMaxCurve(1.0f, 1.7f);
            main.startSpeed = 0f;
            main.startColor = new Color(0.86f, 0.86f, 0.88f, 0.42f);
            main.gravityModifier = -0.02f;
            ParticleSystem.EmissionModule emission = particles.emission;
            emission.enabled = false;              // TyreSmoke emits by hand
            ParticleSystem.ShapeModule shape = particles.shape;
            shape.enabled = false;
            ParticleSystem.SizeOverLifetimeModule size = particles.sizeOverLifetime;
            size.enabled = true;
            size.size = new ParticleSystem.MinMaxCurve(1f, AnimationCurve.EaseInOut(0f, 0.55f, 1f, 2.6f));
            ParticleSystem.ColorOverLifetimeModule colour = particles.colorOverLifetime;
            colour.enabled = true;
            var fade = new Gradient();
            fade.SetKeys(new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(Color.white, 1f) },
                new[] { new GradientAlphaKey(0f, 0f), new GradientAlphaKey(1f, 0.1f), new GradientAlphaKey(0f, 1f) });
            colour.color = fade;
            var renderer = child.GetComponent<ParticleSystemRenderer>();
            renderer.sharedMaterial = material;
            renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            renderer.receiveShadows = false;
            renderer.maxParticleSize = 1.5f;

            if (!root.TryGetComponent(out TyreSmoke smoke)) smoke = root.AddComponent<TyreSmoke>();
            var so = new SerializedObject(smoke);
            so.FindProperty("vehicle").objectReferenceValue = root.GetComponent<VehicleController>();
            so.FindProperty("rearLeft").objectReferenceValue = Wheel(root, "RL");
            so.FindProperty("rearRight").objectReferenceValue = Wheel(root, "RR");
            so.FindProperty("smoke").objectReferenceValue = particles;
            so.ApplyModifiedPropertiesWithoutUndo();
            PrefabUtility.SaveAsPrefabAsset(root, path);
            PrefabUtility.UnloadPrefabContents(root);
        }

        static WheelCollider Wheel(GameObject root, string corner)
        {
            foreach (WheelCollider wheel in root.GetComponentsInChildren<WheelCollider>(true))
                if (wheel.name.EndsWith(corner)) return wheel;
            Debug.LogError($"[Drift] No wheel {corner} on {root.name}");
            return null;
        }

        /// <summary>A variant of the rival car with the drift config, a drift driver and its own tyre marks.</summary>
        static GameObject Prefab(VehicleConfig config)
        {
            var rivalAsset = AssetDatabase.LoadAssetAtPath<GameObject>(RivalCarSetup.PrefabPath);
            var root = (GameObject)PrefabUtility.InstantiatePrefab(rivalAsset);
            root.name = "DriftRivalCar";
            var car = root.GetComponent<VehicleController>();
            var input = root.GetComponent<VehicleInput>();
            var so = new SerializedObject(car);
            so.FindProperty("config").objectReferenceValue = config;
            so.ApplyModifiedPropertiesWithoutUndo();
            car.ApplyConfig();
            root.GetComponent<RivalDriver>().enabled = false;

            var driver = root.AddComponent<DriftDriver>();
            so = new SerializedObject(driver);
            so.FindProperty("car").objectReferenceValue = car;
            so.FindProperty("input").objectReferenceValue = input;
            so.ApplyModifiedPropertiesWithoutUndo();

            var marks = root.AddComponent<SkidmarkRenderer>();
            so = new SerializedObject(marks);
            so.FindProperty("vehicle").objectReferenceValue = car;
            SerializedProperty wheels = so.FindProperty("wheels");
            wheels.arraySize = 4;
            string[] corners = { "FL", "FR", "RL", "RR" };
            for (int i = 0; i < 4; i++) wheels.GetArrayElementAtIndex(i).objectReferenceValue = Wheel(root, corners[i]);
            so.FindProperty("material").objectReferenceValue =
                AssetDatabase.LoadAssetAtPath<Material>("Assets/Materials/Vehicles/Skidmark.mat");
            so.FindProperty("maxSections").intValue = 700;
            so.ApplyModifiedPropertiesWithoutUndo();

            GameObject saved = PrefabUtility.SaveAsPrefabAsset(root, PrefabPath);
            Object.DestroyImmediate(root);
            return saved;
        }
    }
}

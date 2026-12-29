using System.Linq;
using Redline.Racing;
using Redline.Vehicle;
using UnityEditor;
using UnityEngine;

namespace Redline.EditorTools
{
    /// <summary>
    /// REDLINE/Setup Rival Car: import settings and materials of Aventador_Rival.fbx, its config asset and the
    /// RivalCar prefab (the player's rig and colliders, one LODGroup, no camera). Safe to re-run.
    /// </summary>
    public static class RivalCarSetup
    {
        const string FbxPath = "Assets/Models/Vehicles/Aventador/Aventador_Rival.fbx";
        const string PlayerFbxPath = "Assets/Models/Vehicles/Aventador/Aventador.fbx";
        const string MatFolder = "Assets/Materials/Vehicles/Aventador";
        public const string PrefabPath = "Assets/Prefabs/Vehicles/RivalCar.prefab";
        const string PlayerPrefabPath = "Assets/Prefabs/Vehicles/PlayerCar.prefab";
        const string ConfigPath = "Assets/Settings/Vehicles/RivalCarConfig.asset";
        const string PlayerConfigPath = "Assets/Settings/Vehicles/PlayerCarConfig.asset";
        const string AudioConfigPath = "Assets/Settings/Vehicles/PlayerCarAudioConfig.asset";
        const int RivalLayer = 2;   // built-in "Ignore Raycast": the chase camera's collision cast leaves rivals out
        static readonly string[] Corners = { "FL", "FR", "RL", "RR" };

        [MenuItem("REDLINE/Setup Rival Car")]
        public static void Run()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode) { Debug.LogError("[Rival] Edit Mode only."); return; }
            ConfigureImport();
            BuildPrefab(Config());
            AssetDatabase.SaveAssets();
            Debug.Log("[Rival] Prefab ready: " + PrefabPath);
        }

        static Material Copy(string name, string from)
        {
            string path = $"{MatFolder}/{name}.mat";
            var material = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (material != null) return material;
            material = new Material(AssetDatabase.LoadAssetAtPath<Material>($"{MatFolder}/{from}.mat")) { name = name };
            AssetDatabase.CreateAsset(material, path);
            return material;
        }

        static void Colour(Material material, Color colour, bool canGlow)
        {
            material.SetColor("_BaseColor", colour);
            if (canGlow)
            {
                material.EnableKeyword("_EMISSION");                  // present in builds, dark until a script sets it
                material.SetColor("_EmissionColor", Color.black);
                material.globalIlluminationFlags = MaterialGlobalIlluminationFlags.None;
            }
            EditorUtility.SetDirty(material);
        }

        static void ConfigureImport()
        {
            Copy("RL_Car_Paint_Door", "RL_Car_Paint");
            Colour(Copy("RL_Police_Base", "RL_Gloss_Black"), new Color(0.05f, 0.05f, 0.06f), false);
            Colour(Copy("RL_Police_Red", "RL_Gloss_Black"), new Color(0.55f, 0.03f, 0.03f), true);
            Colour(Copy("RL_Police_Blue", "RL_Gloss_Black"), new Color(0.03f, 0.08f, 0.55f), true);
            AssetDatabase.SaveAssets();

            var player = (ModelImporter)AssetImporter.GetAtPath(PlayerFbxPath);
            var imp = (ModelImporter)AssetImporter.GetAtPath(FbxPath);
            imp.globalScale = player.globalScale;
            imp.useFileScale = player.useFileScale;
            imp.bakeAxisConversion = player.bakeAxisConversion;
            imp.importCameras = player.importCameras;
            imp.importLights = player.importLights;
            imp.importAnimation = player.importAnimation;
            imp.animationType = player.animationType;
            imp.addCollider = player.addCollider;
            imp.generateSecondaryUV = player.generateSecondaryUV;
            imp.isReadable = player.isReadable;
            imp.meshCompression = player.meshCompression;
            imp.importNormals = player.importNormals;
            imp.importTangents = player.importTangents;
            foreach (string guid in AssetDatabase.FindAssets("t:Material", new[] { MatFolder }))
            {
                var material = AssetDatabase.LoadAssetAtPath<Material>(AssetDatabase.GUIDToAssetPath(guid));
                imp.AddRemap(new AssetImporter.SourceAssetIdentifier(typeof(Material), material.name), material);
            }
            imp.SaveAndReimport();
        }

        /// <summary>A copy of the player's tuning with full assists, which the computer driver needs.</summary>
        static VehicleConfig Config()
        {
            var config = AssetDatabase.LoadAssetAtPath<VehicleConfig>(ConfigPath);
            if (config != null) return config;
            AssetDatabase.CopyAsset(PlayerConfigPath, ConfigPath);
            config = AssetDatabase.LoadAssetAtPath<VehicleConfig>(ConfigPath);
            config.name = "RivalCarConfig";
            config.tractionControlStrength = 1f;
            config.stabilityStrength = 1f;
            EditorUtility.SetDirty(config);
            return config;
        }

        static void BuildPrefab(VehicleConfig config)
        {
            var player = AssetDatabase.LoadAssetAtPath<GameObject>(PlayerPrefabPath);
            var root = new GameObject("RivalCar");
            var model = (GameObject)PrefabUtility.InstantiatePrefab(AssetDatabase.LoadAssetAtPath<GameObject>(FbxPath));
            PrefabUtility.UnpackPrefabInstance(model, PrefabUnpackMode.Completely, InteractionMode.AutomatedAction);
            model.name = "Model";
            model.transform.SetParent(root.transform, false);
            foreach (LODGroup group in model.GetComponentsInChildren<LODGroup>(true)) Object.DestroyImmediate(group);

            var levels = new[] { new System.Collections.Generic.List<Renderer>(), new System.Collections.Generic.List<Renderer>(),
                                 new System.Collections.Generic.List<Renderer>() };
            var wheels = new Transform[4];
            var spins = new Transform[4];
            for (int i = 0; i < 4; i++)
            {
                wheels[i] = model.transform.Find("Wheel_" + Corners[i]);
                spins[i] = new GameObject($"Wheel_{Corners[i]}_Spin").transform;
                spins[i].SetParent(wheels[i], false);
                for (int lod = 0; lod < 3; lod++)
                {
                    Transform mesh = wheels[i].Find($"Wheel_{Corners[i]}_LOD{lod}");
                    mesh.SetParent(spins[i], false);
                    // The LOD1 wheel meshes are jagged: LOD0 wheels serve both near levels, LOD1 wheels none.
                    if (lod == 0) { levels[0].Add(mesh.GetComponent<Renderer>()); levels[1].Add(mesh.GetComponent<Renderer>()); }
                    else if (lod == 2) levels[2].Add(mesh.GetComponent<Renderer>());
                    else mesh.gameObject.SetActive(false);
                }
            }
            for (int lod = 0; lod < 3; lod++) levels[lod].Add(model.transform.Find("Chassis_LOD" + lod).GetComponent<Renderer>());
            model.transform.Find("PoliceBar").gameObject.SetActive(false);

            var lodGroup = root.AddComponent<LODGroup>();
            lodGroup.SetLODs(new[]
            {
                new LOD(0.22f, levels[0].ToArray()), new LOD(0.07f, levels[1].ToArray()), new LOD(0.006f, levels[2].ToArray())
            });
            lodGroup.RecalculateBounds();

            // Same colliders as the player's car.
            foreach (string name in new[] { "Colliders", "WheelColliders" })
            {
                var copy = Object.Instantiate(player.transform.Find(name).gameObject, root.transform);
                copy.name = name;
            }
            var cols = new WheelCollider[4];
            for (int i = 0; i < 4; i++)
                cols[i] = root.transform.Find("WheelColliders/WheelCollider_" + Corners[i]).GetComponent<WheelCollider>();

            root.AddComponent<Rigidbody>();
            var input = root.AddComponent<VehicleInput>();
            Set(input, "scripted", p => p.boolValue = true);
            var controller = root.AddComponent<VehicleController>();
            var visuals = root.AddComponent<VehicleVisuals>();
            var driver = root.AddComponent<RivalDriver>();
            var rival = root.AddComponent<RivalCar>();

            var so = new SerializedObject(controller);
            so.FindProperty("config").objectReferenceValue = config;
            so.FindProperty("input").objectReferenceValue = input;
            so.FindProperty("frontLeft").objectReferenceValue = cols[0];
            so.FindProperty("frontRight").objectReferenceValue = cols[1];
            so.FindProperty("rearLeft").objectReferenceValue = cols[2];
            so.FindProperty("rearRight").objectReferenceValue = cols[3];
            so.ApplyModifiedPropertiesWithoutUndo();

            so = new SerializedObject(visuals);
            SerializedProperty array = so.FindProperty("wheels");
            array.arraySize = 4;
            for (int i = 0; i < 4; i++)
            {
                SerializedProperty e = array.GetArrayElementAtIndex(i);
                e.FindPropertyRelative("collider").objectReferenceValue = cols[i];
                e.FindPropertyRelative("wheel").objectReferenceValue = wheels[i];
                e.FindPropertyRelative("spin").objectReferenceValue = spins[i];
            }
            so.FindProperty("vehicle").objectReferenceValue = controller;
            var rear = AssetDatabase.LoadAssetAtPath<Material>(MatFolder + "/RL_Light_Rear.mat");
            so.FindProperty("brakeLightRenderer").objectReferenceValue = levels[0].Last();
            so.FindProperty("brakeLightMaterial").objectReferenceValue = rear;
            so.ApplyModifiedPropertiesWithoutUndo();

            so = new SerializedObject(driver);
            so.FindProperty("car").objectReferenceValue = controller;
            so.FindProperty("input").objectReferenceValue = input;
            so.ApplyModifiedPropertiesWithoutUndo();

            var audioConfig = AssetDatabase.LoadAssetAtPath<VehicleAudioConfig>(AudioConfigPath);
            float low = audioConfig.layerRpms[audioConfig.layerRpms.Length / 3];
            float high = audioConfig.layerRpms[audioConfig.layerRpms.Length * 2 / 3];

            rival.car = controller;
            rival.input = input;
            rival.driver = driver;
            so = new SerializedObject(rival);
            var renderers = levels.SelectMany(l => l).Distinct().ToArray();
            SetArray(so.FindProperty("body"), renderers);
            SetArray(so.FindProperty("paint"), new Object[]
            {
                AssetDatabase.LoadAssetAtPath<Material>(MatFolder + "/RL_Car_Paint.mat"),
                AssetDatabase.LoadAssetAtPath<Material>(MatFolder + "/RL_Car_Paint_Door.mat")
            });
            so.FindProperty("engineLow").objectReferenceValue = Engine(root.transform, "EngineLow", low);
            so.FindProperty("engineHigh").objectReferenceValue = Engine(root.transform, "EngineHigh", high);
            so.FindProperty("lowRpm").floatValue = low;
            so.FindProperty("highRpm").floatValue = high;
            so.ApplyModifiedPropertiesWithoutUndo();

            foreach (Transform t in root.GetComponentsInChildren<Transform>(true)) t.gameObject.layer = RivalLayer;
            controller.ApplyConfig();
            PrefabUtility.SaveAsPrefabAsset(root, PrefabPath);
            Object.DestroyImmediate(root);
        }

        static AudioSource Engine(Transform root, string name, float rpm)
        {
            var go = new GameObject(name);
            go.transform.SetParent(root, false);
            go.transform.localPosition = new Vector3(0f, 0.6f, -1.4f);
            var source = go.AddComponent<AudioSource>();
            source.clip = AssetDatabase.LoadAssetAtPath<AudioClip>($"Assets/Audio/Vehicles/engine_on_{Mathf.RoundToInt(rpm)}.wav");
            if (source.clip == null) Debug.LogError("[Rival] Missing engine loop for " + rpm);
            source.playOnAwake = false;
            source.loop = true;
            source.volume = 0f;
            source.priority = 160;
            source.spatialBlend = 1f;
            source.dopplerLevel = 0.5f;
            source.rolloffMode = AudioRolloffMode.Linear;
            source.minDistance = 5f;
            source.maxDistance = 90f;
            return source;
        }

        static void Set(Object target, string field, System.Action<SerializedProperty> change)
        {
            var so = new SerializedObject(target);
            change(so.FindProperty(field));
            so.ApplyModifiedPropertiesWithoutUndo();
        }

        static void SetArray(SerializedProperty array, Object[] values)
        {
            array.arraySize = values.Length;
            for (int i = 0; i < values.Length; i++) array.GetArrayElementAtIndex(i).objectReferenceValue = values[i];
        }
    }
}

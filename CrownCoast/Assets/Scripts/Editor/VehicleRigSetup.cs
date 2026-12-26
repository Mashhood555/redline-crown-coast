using System.IO;
using Redline.Vehicle;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.SceneManagement;

namespace Redline.EditorTools
{
    /// <summary>
    /// Builds the drivable rig on PlayerCar.prefab (Rigidbody, WheelColliders, scripts, serialized references),
    /// creates the PlayerCarConfig asset if missing and sets up the single scene camera.
    /// Safe to re-run: existing objects and components are updated in place, an existing config is never overwritten.
    /// </summary>
    public static class VehicleRigSetup
    {
        const string PrefabPath = "Assets/Prefabs/Vehicles/PlayerCar.prefab";
        const string ConfigFolder = "Assets/Settings/Vehicles";
        const string ConfigPath = ConfigFolder + "/PlayerCarConfig.asset";
        const string ScenePath = "Assets/Scenes/VehicleTest.unity";

        const string SkidShaderPath = "Assets/Materials/Vehicles/Skidmark.shader";
        const string SkidMaterialPath = "Assets/Materials/Vehicles/Skidmark.mat";
        const string RearLightMaterialPath = "Assets/Materials/Vehicles/Aventador/RL_Light_Rear.mat";
        const string BlurProfilePath = "Assets/Settings/SpeedBlurProfile.asset";

        static readonly string[] Corners = { "FL", "FR", "RL", "RR" };

        [MenuItem("REDLINE/Setup Vehicle Rig")]
        public static void Run()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode)
            {
                Debug.LogError("[VehicleRigSetup] Run this in Edit Mode.");
                return;
            }

            VehicleConfig config = LoadOrCreateConfig();
            SetupPrefab(config);
            SetupScene();
            AssetDatabase.SaveAssets();
            Debug.Log("[VehicleRigSetup] Vehicle rig ready.");
        }

        static VehicleConfig LoadOrCreateConfig()
        {
            var config = AssetDatabase.LoadAssetAtPath<VehicleConfig>(ConfigPath);
            if (config != null) return config;

            Directory.CreateDirectory(Path.Combine(Directory.GetCurrentDirectory(), ConfigFolder));
            config = ScriptableObject.CreateInstance<VehicleConfig>();
            AssetDatabase.CreateAsset(config, ConfigPath);
            AssetDatabase.SaveAssets();
            Debug.Log("[VehicleRigSetup] Created " + ConfigPath);
            return config;
        }

        // ------------------------------------------------------------------ prefab

        static void SetupPrefab(VehicleConfig config)
        {
            GameObject root = PrefabUtility.LoadPrefabContents(PrefabPath);
            try
            {
                Transform model = root.transform.Find("Model");
                var wheelVis = new Transform[4];
                var spinVis = new Transform[4];
                for (int i = 0; i < 4; i++)
                {
                    wheelVis[i] = model.Find("Wheel_" + Corners[i]);
                    spinVis[i] = wheelVis[i].Find("Wheel_" + Corners[i] + "_Spin");
                }

                GetOrAdd<Rigidbody>(root);

                Vector3[] vp = new Vector3[4];
                for (int i = 0; i < 4; i++) vp[i] = root.transform.InverseTransformPoint(wheelVis[i].position);
                // The modelled wheels are a few mm lopsided; asymmetric colliders make the car pull.
                for (int left = 0; left < 4; left += 2)
                {
                    float halfTrack = left == 0 ? 0.851f : 0.8685f;
                    float axleY = 0.5f * (vp[left].y + vp[left + 1].y), axleZ = 0.5f * (vp[left].z + vp[left + 1].z);
                    vp[left] = new Vector3(-halfTrack, axleY, axleZ);
                    vp[left + 1] = new Vector3(halfTrack, axleY, axleZ);
                }

                // WheelColliders live in their own container beside Model, never inside it.
                Transform container = root.transform.Find("WheelColliders");
                if (container == null)
                {
                    container = new GameObject("WheelColliders").transform;
                    container.SetParent(root.transform, false);
                }
                container.localPosition = Vector3.zero;
                container.localRotation = Quaternion.identity;

                var cols = new WheelCollider[4];
                for (int i = 0; i < 4; i++)
                {
                    // colliderY = visualWheelY + distance - target * distance.
                    // The static-load term (load / spring) of the original brief is deliberately absent: measured in
                    // Play Mode, Unity's WheelCollider spring is pre-loaded for the sprung mass, so the wheel rests
                    // at the target position and including the term sank every visual wheel by ~0.078 m.
                    float y = vp[i].y + config.suspensionDistance - config.targetPosition * config.suspensionDistance;

                    string childName = "WheelCollider_" + Corners[i];
                    Transform t = container.Find(childName);
                    if (t == null)
                    {
                        t = new GameObject(childName).transform;
                        t.SetParent(container, false);
                    }
                    t.localPosition = new Vector3(vp[i].x, y, vp[i].z);
                    t.localRotation = Quaternion.identity;
                    t.localScale = Vector3.one;
                    cols[i] = GetOrAdd<WheelCollider>(t.gameObject);
                }

                var input = GetOrAdd<VehicleInput>(root);
                var controller = GetOrAdd<VehicleController>(root);
                var visuals = GetOrAdd<VehicleVisuals>(root);
                var readout = GetOrAdd<VehicleDebugReadout>(root);

                var so = new SerializedObject(controller);
                so.FindProperty("config").objectReferenceValue = config;
                so.FindProperty("input").objectReferenceValue = input;
                so.FindProperty("frontLeft").objectReferenceValue = cols[0];
                so.FindProperty("frontRight").objectReferenceValue = cols[1];
                so.FindProperty("rearLeft").objectReferenceValue = cols[2];
                so.FindProperty("rearRight").objectReferenceValue = cols[3];
                so.ApplyModifiedPropertiesWithoutUndo();

                so = new SerializedObject(visuals);
                SerializedProperty arr = so.FindProperty("wheels");
                arr.arraySize = 4;
                for (int i = 0; i < 4; i++)
                {
                    SerializedProperty e = arr.GetArrayElementAtIndex(i);
                    e.FindPropertyRelative("collider").objectReferenceValue = cols[i];
                    e.FindPropertyRelative("wheel").objectReferenceValue = wheelVis[i];
                    e.FindPropertyRelative("spin").objectReferenceValue = spinVis[i];
                }
                so.FindProperty("steeringWheel").objectReferenceValue = model.Find("SteeringWheel");
                so.FindProperty("vehicle").objectReferenceValue = controller;
                AssignBrakeLight(so, model);
                so.ApplyModifiedPropertiesWithoutUndo();

                so = new SerializedObject(readout);
                so.FindProperty("vehicle").objectReferenceValue = controller;
                so.FindProperty("input").objectReferenceValue = input;
                so.ApplyModifiedPropertiesWithoutUndo();

                var skid = GetOrAdd<SkidmarkRenderer>(root);
                so = new SerializedObject(skid);
                so.FindProperty("vehicle").objectReferenceValue = controller;
                SerializedProperty skidWheels = so.FindProperty("wheels");
                skidWheels.arraySize = 4;
                for (int i = 0; i < 4; i++) skidWheels.GetArrayElementAtIndex(i).objectReferenceValue = cols[i];
                so.FindProperty("material").objectReferenceValue = LoadOrCreateSkidMaterial();
                so.ApplyModifiedPropertiesWithoutUndo();

                controller.ApplyConfig();   // Rigidbody + WheelCollider values from the config

                PrefabUtility.SaveAsPrefabAsset(root, PrefabPath);
                Debug.Log($"[VehicleRigSetup] Prefab saved. Collider Y front {cols[0].transform.localPosition.y:F4}, rear {cols[2].transform.localPosition.y:F4}");
            }
            finally
            {
                PrefabUtility.UnloadPrefabContents(root);
            }
        }

        // ------------------------------------------------------------------ scene

        static void SetupScene()
        {
            Scene scene = SceneManager.GetActiveScene();
            if (scene.path != ScenePath) scene = EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);

            GameObject carObj = null;
            Transform cameras = null;
            foreach (GameObject go in scene.GetRootGameObjects())
            {
                if (go.GetComponent<VehicleController>() != null) carObj = go;
                Transform c = go.name == "Cameras" ? go.transform : go.transform.Find("Cameras");
                if (c != null) cameras = c;
            }
            if (carObj == null) { Debug.LogError("[VehicleRigSetup] No PlayerCar instance with a VehicleController in the scene."); return; }
            if (cameras == null) { Debug.LogError("[VehicleRigSetup] 'Cameras' group not found in the scene."); return; }

            Transform overview = cameras.Find("OverviewCamera");
            Transform camT = cameras.Find("VehicleCamera");
            bool created = camT == null;
            if (created)
            {
                camT = new GameObject("VehicleCamera").transform;
                camT.SetParent(cameras, false);
                camT.position = carObj.transform.position + new Vector3(0f, 2f, -6f);
            }

            var cam = GetOrAdd<Camera>(camT.gameObject);
            if (created && overview != null)
            {
                // Start from the overview camera's setup (clear flags, URP data), then override what we need.
                var oc = overview.GetComponent<Camera>();
                if (oc != null)
                {
                    UnityEditorInternal.ComponentUtility.CopyComponent(oc);
                    UnityEditorInternal.ComponentUtility.PasteComponentValues(cam);
                }
                var od = overview.GetComponent<UniversalAdditionalCameraData>();
                if (od != null)
                {
                    var nd = GetOrAdd<UniversalAdditionalCameraData>(camT.gameObject);
                    UnityEditorInternal.ComponentUtility.CopyComponent(od);
                    UnityEditorInternal.ComponentUtility.PasteComponentValues(nd);
                }
            }
            cam.enabled = true;
            GetOrAdd<AudioListener>(camT.gameObject).enabled = true;
            camT.gameObject.tag = "MainCamera";

            var controller = carObj.GetComponent<VehicleController>();
            var vc = GetOrAdd<VehicleCamera>(camT.gameObject);
            var so = new SerializedObject(vc);
            so.FindProperty("vehicle").objectReferenceValue = controller;
            so.FindProperty("input").objectReferenceValue = carObj.GetComponent<VehicleInput>();
            so.FindProperty("cockpitAnchor").objectReferenceValue = carObj.transform.Find("Model/CockpitCam");
            so.FindProperty("speedBlurVolume").objectReferenceValue = SetupBlurVolume(cameras);
            so.ApplyModifiedPropertiesWithoutUndo();

            var data = GetOrAdd<UniversalAdditionalCameraData>(camT.gameObject);
            data.renderPostProcessing = true;
            EditorUtility.SetDirty(data);

            // Keep the overview camera object, but it must not render, listen or count as MainCamera.
            if (overview != null)
            {
                var oc = overview.GetComponent<Camera>();
                if (oc != null) oc.enabled = false;
                var ol = overview.GetComponent<AudioListener>();
                if (ol != null) Object.DestroyImmediate(ol);   // exactly one AudioListener in the scene
                overview.gameObject.tag = "Untagged";
                EditorUtility.SetDirty(overview.gameObject);
            }

            EditorUtility.SetDirty(camT.gameObject);
            EditorSceneManager.MarkSceneDirty(scene);
            EditorSceneManager.SaveScene(scene);
        }

        static void AssignBrakeLight(SerializedObject visuals, Transform model)
        {
            var material = AssetDatabase.LoadAssetAtPath<Material>(RearLightMaterialPath);
            foreach (Renderer renderer in model.GetComponentsInChildren<Renderer>(true))
            {
                if (System.Array.IndexOf(renderer.sharedMaterials, material) < 0) continue;
                visuals.FindProperty("brakeLightRenderer").objectReferenceValue = renderer;
                visuals.FindProperty("brakeLightMaterial").objectReferenceValue = material;
                return;
            }
            Debug.LogError("[VehicleRigSetup] No renderer uses " + RearLightMaterialPath);
        }

        static Material LoadOrCreateSkidMaterial()
        {
            var material = AssetDatabase.LoadAssetAtPath<Material>(SkidMaterialPath);
            if (material != null) return material;
            material = new Material(AssetDatabase.LoadAssetAtPath<Shader>(SkidShaderPath));
            AssetDatabase.CreateAsset(material, SkidMaterialPath);
            return material;
        }

        static Volume SetupBlurVolume(Transform parent)
        {
            var profile = AssetDatabase.LoadAssetAtPath<VolumeProfile>(BlurProfilePath);
            if (profile == null)
            {
                profile = ScriptableObject.CreateInstance<VolumeProfile>();
                AssetDatabase.CreateAsset(profile, BlurProfilePath);
                var blur = profile.Add<MotionBlur>();
                blur.intensity.Override(0f);   // the camera raises this with speed
                blur.clamp.Override(0.04f);
                // Post-processing is on only for the blur: cancel the project profile's other effects.
                var bloom = profile.Add<Bloom>();
                bloom.intensity.Override(0f);
                var vignette = profile.Add<Vignette>();
                vignette.intensity.Override(0f);
                var tonemapping = profile.Add<Tonemapping>();
                tonemapping.mode.Override(TonemappingMode.None);
                foreach (VolumeComponent component in profile.components)
                    AssetDatabase.AddObjectToAsset(component, profile);
                AssetDatabase.SaveAssets();
            }

            Transform t = parent.Find("SpeedBlurVolume");
            if (t == null)
            {
                t = new GameObject("SpeedBlurVolume").transform;
                t.SetParent(parent, false);
            }
            var volume = GetOrAdd<Volume>(t.gameObject);
            volume.isGlobal = true;
            volume.priority = 10f;
            volume.weight = 1f;
            volume.sharedProfile = profile;
            return volume;
        }

        static T GetOrAdd<T>(GameObject go) where T : Component
        {
            var c = go.GetComponent<T>();
            return c != null ? c : go.AddComponent<T>();
        }
    }
}

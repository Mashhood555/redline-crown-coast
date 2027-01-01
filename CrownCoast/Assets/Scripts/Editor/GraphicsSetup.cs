using System.Collections.Generic;
using System.IO;
using System.Linq;
using Redline.World;
using UnityEditor;
using UnityEditor.Rendering;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace Redline.EditorTools
{
    /// <summary>
    /// Applies the graphics upgrade to the existing scene and assets. Nothing here rebuilds the world,
    /// moves objects or touches colliders, and every step can be run again.
    /// </summary>
    public static partial class GraphicsSetup
    {
        const string Root = "Assets/Materials/Graphics/";
        const string Textures = "Assets/CC0/Textures/";
        const string Skies = "Assets/CC0/Sky/";
        const string RendererPath = "Assets/Settings/PC_Renderer.asset";
        const string MediumRendererPath = "Assets/Settings/PC_Renderer_Medium.asset";

        // Sun azimuth is shared by all three times of day so the scenery keeps the shading it was laid out for.
        const float SunYaw = 52f;

        [MenuItem("REDLINE/Graphics/Apply 1 - Light")]
        public static void ApplyLight()
        {
            ImportTextures();
            SetUpRenderer();
            SetUpAtmosphere();
            SaveAll();
            Debug.Log("GraphicsSetup: light applied.");
        }

        static void SaveAll()
        {
            AssetDatabase.SaveAssets();
            EditorSceneManager.MarkSceneDirty(EditorSceneManager.GetActiveScene());
            EditorSceneManager.SaveOpenScenes();
        }

        // ------------------------------------------------------------------ roads

        [MenuItem("REDLINE/Graphics/Apply 2 - Roads")]
        public static void ApplyRoads()
        {
            ImportTextures();
            Road("AsphaltMain", "Asphalt025C", new Color(0.72f, 0.72f, 0.74f), 4f, 0.85f, 1f, 1f, 0.6f);
            Road("AsphaltStreet", "Asphalt025C", new Color(0.85f, 0.84f, 0.84f), 3.5f, 0.85f, 1f, 1f, 0.8f);
            Road("AsphaltService", "Asphalt031", new Color(0.82f, 0.79f, 0.75f), 5f, 0.8f, 1f, 1f, 1f);
            Road("Gravel", "Ground067", new Color(0.62f, 0.68f, 0.72f), 3f, 0.4f, 0f, 0f, 0.8f);
            Road("Concrete", "Concrete034", new Color(0.82f, 0.8f, 0.76f), 3f, 0.6f, 0f, 0.5f, 0.6f);
            Paint("PaintWhite", new Color(0.8f, 0.8f, 0.76f));
            Paint("PaintYellow", new Color(0.86f, 0.62f, 0.08f));
            SaveAll();
            Debug.Log("GraphicsSetup: roads applied.");
        }

        static Texture2D Map(string set, string kind) =>
            AssetDatabase.LoadAssetAtPath<Texture2D>($"{Textures}{set}/{set}_{kind}.jpg");

        static void Road(string material, string set, Color tint, float tile, float smoothness, float patches,
                         float cracks, float wear)
        {
            var m = LoadOrCreateMaterial("Assets/World/Generated/" + material + ".mat", "REDLINE/Road");
            m.SetTexture("_BaseMap", Map(set, "color"));
            m.SetTexture("_BumpMap", Map(set, "normal"));
            m.SetTexture("_RoughMap", Map(set, "rough"));
            m.SetTexture("_PatchMap", Map("Asphalt031", "color"));
            m.SetColor("_BaseColor", tint);
            m.SetFloat("_Tile", tile);
            m.SetFloat("_Smoothness", smoothness);
            m.SetFloat("_Patches", patches);
            m.SetFloat("_Cracks", cracks);
            m.SetFloat("_Wear", wear);
            m.enableInstancing = true;
            EditorUtility.SetDirty(m);
        }

        static void Paint(string material, Color colour)
        {
            var m = LoadOrCreateMaterial("Assets/World/Generated/" + material + ".mat", "REDLINE/Paint");
            m.SetColor("_BaseColor", colour);
            EditorUtility.SetDirty(m);
        }

        // ------------------------------------------------------------------ terrain

        [MenuItem("REDLINE/Graphics/Apply 3 - Terrain")]
        public static void ApplyTerrain()
        {
            ImportTextures();
            var material = LoadOrCreateMaterial(Root + "Terrain.mat", "REDLINE/Terrain");
            void Layer(string name, string set, Color tint)
            {
                material.SetTexture("_" + name, Map(set, "color"));
                material.SetTexture("_" + name + "Normal", Map(set, "normal"));
                material.SetColor("_" + name + "Tint", tint);
            }
            // Same order as the terrain layers that were painted: grass, dry grass, rock, sand.
            Layer("Grass", "Grass004", new Color(0.86f, 0.9f, 0.86f));
            Layer("Dry", "Ground037", new Color(0.82f, 0.82f, 0.77f));
            Layer("Rock", "Rock030", new Color(0.95f, 0.9f, 0.84f));
            Layer("Sand", "Ground054", new Color(0.95f, 0.9f, 0.8f));
            material.enableInstancing = true;
            EditorUtility.SetDirty(material);
            foreach (var terrain in InScene<Terrain>())
            {
                terrain.materialTemplate = material;
                terrain.basemapDistance = 20000f;     // the far-distance substitute shader is not used
                EditorUtility.SetDirty(terrain);
            }
            SaveAll();
            Debug.Log("GraphicsSetup: terrain applied.");
        }

        // ------------------------------------------------------------------ buildings and props

        const string Kit = "Assets/World/Kit/Materials/";

        [MenuItem("REDLINE/Graphics/Apply 4 - Buildings and props")]
        public static void ApplyBuildings()
        {
            ImportTextures();
            foreach (var guid in AssetDatabase.FindAssets("t:Material", new[] { "Assets/World/Kit/Materials" }))
            {
                var m = AssetDatabase.LoadAssetAtPath<Material>(AssetDatabase.GUIDToAssetPath(guid));
                string n = m.name;
                if (n.StartsWith("WK_Stucco")) Facade(m, new Vector2(4, 4), 0.35f, 0.05f);
                else if (n.StartsWith("WK_Office")) Facade(m, new Vector2(8, 4), 0.3f, 0.35f);
                else if (n == "WK_Shop") Facade(m, new Vector2(4, 1), 0.75f, 0.1f);
                else if (n.StartsWith("WK_Glass_") && n != "WK_Glass_Clear") Facade(m, new Vector2(8, 4), 0.25f, 0.8f);
                else if (n.StartsWith("WK_Siding") || n.StartsWith("WK_Container") || n == "WK_Metal_Roof")
                    Surface(m, "CorrugatedSteel009", 2.4f, 1f, 0.45f, 0.18f, 1f, 0.55f);
                else if (n == "WK_Plaster") Surface(m, "Plaster001", 3f, 0.7f, 0f, 0.12f, 1f, 0.8f);
                else if (n == "WK_Roof_Flat") Surface(m, "Concrete034", 4f, 0.6f, 0f, 0.2f, 0f, 1f);
                else if (n == "WK_Roof_Tile")
                {
                    m.SetColor("_BaseColor", new Color(0.66f, 0.3f, 0.19f));
                    Surface(m, "RoofingTiles013A", 2.5f, 0.9f, 0f, 0.25f, 1f, 1f);
                }
                else if (n == "WK_Paving")
                {
                    m.SetColor("_BaseColor", new Color(0.62f, 0.59f, 0.54f));
                    Surface(m, "PavingStones128", 1.8f, 0.8f, 0f, 0.1f, 0.7f, 0.55f);
                }
                else if (n == "WK_Stone")
                {
                    m.SetColor("_BaseColor", new Color(0.55f, 0.5f, 0.43f));
                    Surface(m, "Bricks097", 2.2f, 0.7f, 0f, 0.15f, 0.75f, 0.9f);
                }
                else if (n == "WK_Rock") Surface(m, "Rock030", 4f, 0.7f, 0f, 0.2f, 0f, 1f);
                else if (n == "WK_Wood") Surface(m, "Wood049", 1.2f, 0.9f, 0f, 0.15f, 0.35f, 0.9f);
                else if (n == "WK_Metal_Dark" || n == "WK_Metal_Light") Surface(m, "Metal032", 1.5f, 1f, 0.85f, 0.1f, 1f, 0.4f);
                else if (n == "WK_White_Metal" || n == "WK_Yellow" || n == "WK_Red" || n == "WK_Black" || n == "WK_Crane")
                    Surface(m, "Metal032", 2f, 0.7f, 0.15f, 0.1f, 1f, 0.35f);
                else if (n == "WK_Lamp")
                {
                    Surface(m, "Plaster001", 1f, 0.5f, 0f, 0f, 1f, 0.1f);
                    m.SetColor("_Glow", new Color(1f, 0.74f, 0.42f) * 6f);
                }
            }
            SaveAll();
            Debug.Log("GraphicsSetup: buildings applied.");
        }

        // Recolour 1: keep the material's colour and take only grain from the photograph.
        static void Surface(Material m, string set, float tile, float smoothness, float metallic, float variation,
                            float recolour, float detail)
        {
            Color colour = m.GetColor("_BaseColor");
            if (recolour < 1f && recolour <= 0f) colour = Color.Lerp(Color.white, colour, 0.25f);
            m.shader = Shader.Find("REDLINE/Surface");
            m.SetTexture("_BaseMap", Map(set, "color"));
            m.SetTexture("_BumpMap", Map(set, "normal"));
            m.SetTexture("_RoughMap", Map(set, "rough"));
            m.SetTextureScale("_BaseMap", Vector2.one);
            m.SetColor("_BaseColor", colour);
            m.SetFloat("_Tile", tile);
            m.SetFloat("_Smoothness", smoothness);
            m.SetFloat("_Metallic", metallic);
            m.SetFloat("_Variation", variation);
            m.SetFloat("_Recolour", recolour);
            m.SetFloat("_Detail", detail);
            m.enableInstancing = true;
            EditorUtility.SetDirty(m);
        }

        static void Facade(Material m, Vector2 cells, float litShare, float mirror)
        {
            var mask = m.shader.name == "REDLINE/Facade" ? m.GetTexture("_MaskMap") : m.GetTexture("_MetallicGlossMap");
            m.shader = Shader.Find("REDLINE/Facade");
            m.SetTexture("_MaskMap", mask);
            m.SetTexture("_WallMap", Map("Plaster001", "color"));
            m.SetTexture("_WallNormal", Map("Plaster001", "normal"));
            m.SetVector("_Cells", cells);
            m.SetFloat("_LitShare", litShare);
            m.SetFloat("_GlassMetal", mirror);
            m.enableInstancing = true;
            EditorUtility.SetDirty(m);
        }

        // ------------------------------------------------------------------ sea, trees and grass

        [MenuItem("REDLINE/Graphics/Apply 5 - Sea, trees and grass")]
        public static void ApplyNature()
        {
            var water = AssetDatabase.LoadAssetAtPath<Material>("Assets/World/Generated/Water.mat");
            water.shader = Shader.Find("REDLINE/Water");
            water.SetColor("_Shallow", new Color(0.07f, 0.36f, 0.36f));
            water.SetColor("_Deep", new Color(0.008f, 0.075f, 0.13f));
            water.SetFloat("_Ripple", 0.22f);
            EditorUtility.SetDirty(water);

            foreach (var guid in AssetDatabase.FindAssets("t:Material", new[] { "Assets/World/Kit/Materials" }))
            {
                var m = AssetDatabase.LoadAssetAtPath<Material>(AssetDatabase.GUIDToAssetPath(guid));
                bool leaf = m.name.StartsWith("WK_Leaf"), bark = m.name.StartsWith("WK_Bark");
                if (!leaf && !bark) continue;
                m.shader = Shader.Find("REDLINE/Foliage");
                bool palm = m.name.Contains("Palm");
                Color tint = !leaf ? new Color(0.9f, 0.86f, 0.8f)
                    : m.name == "WK_Leaf_Pine" ? new Color(0.86f, 0.9f, 0.74f)
                    : m.name == "WK_Leaf_Olive" ? new Color(0.96f, 1f, 0.9f)
                    : new Color(0.95f, 0.96f, 0.82f);
                m.SetColor("_BaseColor", tint);
                m.SetFloat("_Cutoff", leaf ? 0.45f : 0f);
                m.SetFloat("_Sway", palm ? 1.8f : 1f);
                m.SetFloat("_Flutter", leaf ? (palm ? 0.8f : 0.45f) : 0f);
                m.SetFloat("_Translucency", leaf ? 1f : 0f);
                m.SetFloat("_Variation", leaf ? 0.65f : 0.3f);
                m.SetFloat("_Grooves", bark && !palm ? 1f : 0f);
                m.SetFloat("_Cull", leaf ? 0f : 2f);
                m.enableInstancing = true;
                EditorUtility.SetDirty(m);
            }
            SaveAll();
            Debug.Log("GraphicsSetup: sea, trees and grass applied.");
        }

        // ------------------------------------------------------------------ import

        static void ImportTextures()
        {
            foreach (var path in Directory.GetFiles(Textures, "*.jpg", SearchOption.AllDirectories))
            {
                var importer = (TextureImporter)AssetImporter.GetAtPath(path.Replace('\\', '/'));
                bool normal = path.EndsWith("_normal.jpg");
                bool data = normal || path.EndsWith("_rough.jpg");
                var type = normal ? TextureImporterType.NormalMap : TextureImporterType.Default;
                if (importer.textureType == type && importer.sRGBTexture == !data && importer.anisoLevel == 8) continue;
                importer.textureType = type;
                importer.sRGBTexture = !data;
                importer.maxTextureSize = 2048;
                importer.anisoLevel = 8;
                importer.wrapMode = TextureWrapMode.Repeat;
                importer.SaveAndReimport();
            }
            foreach (var path in Directory.GetFiles(Skies, "*.hdr"))
            {
                var importer = (TextureImporter)AssetImporter.GetAtPath(path);
                if (importer.maxTextureSize == 4096 && !importer.mipmapEnabled) continue;
                importer.textureShape = TextureImporterShape.Texture2D;
                importer.maxTextureSize = 4096;
                importer.mipmapEnabled = false;
                importer.wrapModeU = TextureWrapMode.Repeat;
                importer.wrapModeV = TextureWrapMode.Clamp;
                importer.textureCompression = TextureImporterCompression.CompressedHQ;
                importer.SaveAndReimport();
            }
        }

        // ------------------------------------------------------------------ renderer

        static void SetUpRenderer()
        {
            // Surface Cache GI is not used: it took 3 GB of memory on the 16 GB target, allocated 8 MB a
            // frame and stopped rendering when the renderer was switched (see gfx/performance.md).
            // Medium draws with its own renderer, without screen space reflections.
            if (AssetDatabase.LoadAssetAtPath<ScriptableRendererData>(MediumRendererPath) == null)
                AssetDatabase.CopyAsset(RendererPath, MediumRendererPath);
            var medium = AssetDatabase.LoadAssetAtPath<ScriptableRendererData>(MediumRendererPath);
            RemoveFeatures(medium, f => f is ScreenSpaceReflectionRendererFeature || f is SurfaceCacheGIRendererFeature);
            var pipeline = new SerializedObject(AssetDatabase.LoadAssetAtPath<UniversalRenderPipelineAsset>("Assets/Settings/PC_RPAsset.asset"));
            var renderers = pipeline.FindProperty("m_RendererDataList");
            renderers.arraySize = 2;
            renderers.GetArrayElementAtIndex(1).objectReferenceValue = medium;
            pipeline.ApplyModifiedProperties();

            var data = AssetDatabase.LoadAssetAtPath<ScriptableRendererData>(RendererPath);
            AddFeature<ScreenSpaceReflectionRendererFeature>(data, "ScreenSpaceReflection");
            RemoveFeatures(data, f => f is SurfaceCacheGIRendererFeature);
        }

        static void RemoveFeatures(ScriptableRendererData data, System.Func<Object, bool> unwanted)
        {
            var serialized = new SerializedObject(data);
            var features = serialized.FindProperty("m_RendererFeatures");
            var map = serialized.FindProperty("m_RendererFeatureMap");
            for (int i = features.arraySize - 1; i >= 0; i--)
            {
                var feature = features.GetArrayElementAtIndex(i).objectReferenceValue;
                if (!unwanted(feature)) continue;
                features.GetArrayElementAtIndex(i).objectReferenceValue = null;
                features.DeleteArrayElementAtIndex(i);
                map.DeleteArrayElementAtIndex(i);
                Object.DestroyImmediate(feature, true);
            }
            serialized.ApplyModifiedProperties();
            EditorUtility.SetDirty(data);
        }

        static void AddFeature<T>(ScriptableRendererData data, string name) where T : ScriptableRendererFeature
        {
            if (data.rendererFeatures.Any(f => f is T)) return;
            var feature = ScriptableObject.CreateInstance<T>();
            feature.name = name;
            AssetDatabase.AddObjectToAsset(feature, data);
            AssetDatabase.TryGetGUIDAndLocalFileIdentifier(feature, out _, out long id);
            var serialized = new SerializedObject(data);
            var features = serialized.FindProperty("m_RendererFeatures");
            var map = serialized.FindProperty("m_RendererFeatureMap");
            int index = features.arraySize;
            features.arraySize = index + 1;
            features.GetArrayElementAtIndex(index).objectReferenceValue = feature;
            map.arraySize = index + 1;
            map.GetArrayElementAtIndex(index).longValue = id;
            serialized.ApplyModifiedProperties();
            EditorUtility.SetDirty(data);
        }

        // ------------------------------------------------------------------ sky and volumes

        static Material Sky(string name, string hdri, float exposure, float ceiling, float sunAzimuthInImage)
        {
            var material = LoadOrCreateMaterial(Root + name + ".mat", "REDLINE/Sky");
            material.SetTexture("_MainTex", AssetDatabase.LoadAssetAtPath<Texture2D>(Skies + hdri + ".hdr"));
            material.SetFloat("_Exposure", exposure);
            material.SetFloat("_Ceiling", ceiling);
            // The shader looks the image up at (view direction rotated by this), which carries the sun
            // in the picture onto the directional light.
            float wanted = SunYaw + 180f;
            float inImage = 90f - sunAzimuthInImage;
            material.SetFloat("_Rotation", Mathf.Repeat(wanted - inImage, 360f));
            EditorUtility.SetDirty(material);
            return material;
        }

        static Material LoadOrCreateMaterial(string path, string shader)
        {
            var material = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (material == null)
            {
                material = new Material(Shader.Find(shader));
                AssetDatabase.CreateAsset(material, path);
            }
            else material.shader = Shader.Find(shader);
            return material;
        }

        static VolumeProfile NewProfile(string name)
        {
            string path = Root + name + ".asset";
            var profile = AssetDatabase.LoadAssetAtPath<VolumeProfile>(path);
            if (profile == null)
            {
                profile = ScriptableObject.CreateInstance<VolumeProfile>();
                AssetDatabase.CreateAsset(profile, path);
            }
            foreach (var old in profile.components.ToArray()) Object.DestroyImmediate(old, true);
            profile.components.Clear();
            return profile;
        }

        static T Add<T>(VolumeProfile profile) where T : VolumeComponent
        {
            var component = profile.Add<T>(false);
            component.name = typeof(T).Name;
            AssetDatabase.AddObjectToAsset(component, profile);
            EditorUtility.SetDirty(profile);
            return component;
        }

        // The occlusion override keeps its parameters private, so it is edited through serialisation.
        static void AmbientOcclusion(VolumeProfile profile, ScreenSpaceAmbientOcclusionMode mode, float intensity,
                                     float radius, bool downsample)
        {
            var ao = Add<ScreenSpaceAmbientOcclusionVolumeOverride>(profile);
            var serialized = new SerializedObject(ao);
            void Set(string name, System.Action<SerializedProperty> write)
            {
                serialized.FindProperty(name + ".m_OverrideState").boolValue = true;
                write(serialized.FindProperty(name + ".m_Value"));
            }
            Set("m_Mode", p => p.intValue = (int)mode);
            Set("m_Quality", p => p.intValue = (int)ScreenSpaceAmbientOcclusionQuality.Custom);
            Set("m_Intensity", p => p.floatValue = intensity);
            Set("m_Radius", p => p.floatValue = radius);
            Set("m_DirectLightingStrength", p => p.floatValue = 0.25f);
            Set("m_FalloffDistance", p => p.floatValue = 120f);
            Set("m_Downsample", p => p.boolValue = downsample);
            serialized.ApplyModifiedProperties();
        }

        static VolumeProfile TimeProfile(string name, float exposure, float contrast, float saturation,
                                         float temperature, float bloomThreshold, float bloom)
        {
            var profile = NewProfile(name);

            Add<Tonemapping>(profile).mode.Override(TonemappingMode.Neutral);

            var colour = Add<ColorAdjustments>(profile);
            colour.postExposure.Override(exposure);
            colour.contrast.Override(contrast);
            colour.saturation.Override(saturation);

            Add<WhiteBalance>(profile).temperature.Override(temperature);

            var glow = Add<Bloom>(profile);
            glow.threshold.Override(bloomThreshold);
            glow.intensity.Override(bloom);
            glow.scatter.Override(0.6f);
            glow.clamp.Override(8f);
            glow.highQualityFiltering.Override(false);

            AmbientOcclusion(profile, ScreenSpaceAmbientOcclusionMode.GTAO, 0.8f, 0.6f, true);

            var reflections = Add<ScreenSpaceReflectionVolumeSettings>(profile);
            reflections.mode.Override(ScreenSpaceReflectionVolumeSettings.ReflectionMode.OpaquesOnly);
            reflections.resolution.Override(ScreenSpaceReflectionVolumeSettings.Resolution.Half);
            reflections.maxRaySteps.Override(32);
            reflections.minimumSmoothness.Override(0.35f);
            reflections.smoothnessFadeStart.Override(0.5f);
            return profile;
        }

        static VolumeProfile MediumProfile()
        {
            var profile = NewProfile("MediumGraphics");
            AmbientOcclusion(profile, ScreenSpaceAmbientOcclusionMode.SSAO, 0.5f, 0.35f, true);
            return profile;
        }

        // ------------------------------------------------------------------ scene

        static GameObject Child(Transform parent, string name)
        {
            var found = parent.Find(name);
            if (found != null) return found.gameObject;
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            return go;
        }

        static T Get<T>(GameObject go) where T : Component
        {
            var component = go.GetComponent<T>();
            return component != null ? component : go.AddComponent<T>();
        }

        static IEnumerable<T> InScene<T>() where T : Component =>
            EditorSceneManager.GetActiveScene().GetRootGameObjects().SelectMany(r => r.GetComponentsInChildren<T>(true));

        static void SetUpAtmosphere()
        {
            var scene = EditorSceneManager.GetActiveScene();
            var rootObject = scene.GetRootGameObjects().FirstOrDefault(r => r.name == "Graphics") ?? new GameObject("Graphics");
            var root = rootObject.transform;
            var atmosphere = Get<Atmosphere>(rootObject);

            var day = Sky("SkyDay", "kloofendal_48d_partly_cloudy_puresky_4k", 0.95f, 12f, -34.3f);
            var sunset = Sky("SkySunset", "belfast_sunset_puresky_4k", 0.6f, 8f, -37.7f);
            var night = Sky("SkyNight", "kloppenheim_02_puresky_4k", 0.3f, 4f, -35.6f);

            var timeVolume = Get<Volume>(Child(root, "TimeVolume"));
            timeVolume.priority = 12;
            var mediumVolume = Get<Volume>(Child(root, "MediumVolume"));
            mediumVolume.priority = 13;
            mediumVolume.sharedProfile = MediumProfile();

            var sun = InScene<Light>().First(l => l.type == LightType.Directional);

            var world = Get<ReflectionProbe>(Child(root, "Probe_World"));
            world.transform.position = new Vector3(1250f, 90f, 1250f);
            world.size = new Vector3(3200f, 900f, 3200f);
            world.importance = 0;
            var probes = InScene<ReflectionProbe>().ToArray();
            // Only the world probe stays on, and it captures the sky alone: the local probes painted olive,
            // blocky patches of verge onto the car paint. Without any probe the baked day sky is reflected
            // even at night.
            foreach (var probe in probes)
            {
                probe.enabled = probe == world;
                if (probe == world) probe.cullingMask = 0;
                probe.mode = ReflectionProbeMode.Realtime;
                probe.refreshMode = ReflectionProbeRefreshMode.ViaScripting;
                probe.timeSlicingMode = ReflectionProbeTimeSlicingMode.NoTimeSlicing;
                probe.resolution = 128;
                probe.farClipPlane = 3000f;
                probe.shadowDistance = 100f;
                probe.hdr = true;
                probe.boxProjection = probe != world;
            }
            int quality = QualitySettings.GetQualityLevel();
            for (int i = 0; i < QualitySettings.names.Length; i++)
            {
                QualitySettings.SetQualityLevel(i, false);
                QualitySettings.realtimeReflectionProbes = true;
            }
            QualitySettings.SetQualityLevel(quality, false);

            var heads = LampHeads();
            var poolRoot = Child(root, "LampLights").transform;
            var pool = new Light[14];
            for (int i = 0; i < pool.Length; i++)
            {
                var light = Get<Light>(Child(poolRoot, "Lamp" + i));
                light.type = LightType.Spot;
                light.spotAngle = 150f;
                light.innerSpotAngle = 60f;
                light.range = 30f;
                light.color = new Color(1f, 0.76f, 0.47f);
                light.shadows = LightShadows.None;
                light.transform.rotation = Quaternion.Euler(90f, 0f, 0f);
                light.enabled = false;
                pool[i] = light;
            }

            var car = InScene<Redline.Vehicle.VehicleController>().First(v => v.name == "PlayerCar").transform;
            var headlights = Child(car, "Headlights");
            for (int side = -1; side <= 1; side += 2)
            {
                var light = Get<Light>(Child(headlights.transform, side < 0 ? "Left" : "Right"));
                light.type = LightType.Spot;
                light.transform.localPosition = new Vector3(0.65f * side, 0.62f, 2.15f);
                light.transform.localRotation = Quaternion.Euler(5f, 1.5f * side, 0f);
                light.spotAngle = 70f;
                light.innerSpotAngle = 30f;
                light.range = 80f;
                light.intensity = 800f;
                light.color = new Color(0.93f, 0.95f, 1f);
                light.shadows = LightShadows.None;
            }
            headlights.SetActive(false);

            var serialized = new SerializedObject(atmosphere);
            var looks = serialized.FindProperty("looks");
            looks.arraySize = 3;
            void Look(int index, Material sky, float elevation, Color sunColor, float intensity, Color fog, float density,
                      Color ambientSky, Color ambientHorizon, Color ambientGround, float reflection, VolumeProfile profile, float wetness, bool lamps, bool headlight)
            {
                var look = looks.GetArrayElementAtIndex(index);
                look.FindPropertyRelative("sky").objectReferenceValue = sky;
                look.FindPropertyRelative("sunEuler").vector3Value = new Vector3(elevation, SunYaw, 0f);
                look.FindPropertyRelative("sunColor").colorValue = sunColor;
                look.FindPropertyRelative("sunIntensity").floatValue = intensity;
                look.FindPropertyRelative("fogColor").colorValue = fog;
                look.FindPropertyRelative("fogDensity").floatValue = density;
                look.FindPropertyRelative("ambientSky").colorValue = ambientSky;
                look.FindPropertyRelative("ambientHorizon").colorValue = ambientHorizon;
                look.FindPropertyRelative("ambientGround").colorValue = ambientGround;
                look.FindPropertyRelative("reflectionIntensity").floatValue = reflection;
                look.FindPropertyRelative("profile").objectReferenceValue = profile;
                look.FindPropertyRelative("wetness").floatValue = wetness;
                look.FindPropertyRelative("lamps").boolValue = lamps;
                look.FindPropertyRelative("headlights").boolValue = headlight;
            }
            Look(0, day, 47.9f, new Color(1f, 0.94f, 0.85f), 1.7f, new Color(0.62f, 0.73f, 0.86f), 0.00028f, new Color(0.66f, 0.76f, 0.95f), new Color(0.68f, 0.69f, 0.71f), new Color(0.4f, 0.36f, 0.3f), 1f,
                 TimeProfile("TimeDay", 0f, 8f, 4f, 3f, 1.15f, 0.18f), 0f, false, false);
            Look(1, sunset, 9f, new Color(1f, 0.6f, 0.33f), 1.7f, new Color(0.74f, 0.55f, 0.48f), 0.00035f, new Color(0.48f, 0.46f, 0.66f), new Color(0.72f, 0.52f, 0.46f), new Color(0.26f, 0.2f, 0.18f), 1f,
                 TimeProfile("TimeSunset", 0f, 8f, 6f, 6f, 1.1f, 0.25f), 0f, false, true);
            Look(2, night, 24f, new Color(0.56f, 0.66f, 0.95f), 0.35f, new Color(0.028f, 0.04f, 0.07f), 0.0006f, new Color(0.1f, 0.14f, 0.24f), new Color(0.11f, 0.12f, 0.17f), new Color(0.05f, 0.05f, 0.06f), 1f,
                 TimeProfile("TimeNight", 0.15f, 6f, -4f, -6f, 0.95f, 0.45f), 0.85f, true, true);

            serialized.FindProperty("sun").objectReferenceValue = sun;
            serialized.FindProperty("timeVolume").objectReferenceValue = timeVolume;
            serialized.FindProperty("mediumVolume").objectReferenceValue = mediumVolume;
            serialized.FindProperty("headlights").objectReferenceValue = headlights;
            FillArray(serialized.FindProperty("probes"), probes.Where(probe => probe.enabled).ToArray());
            FillArray(serialized.FindProperty("lampPool"), pool);
            serialized.FindProperty("lampIntensity").floatValue = 260f;
            var lampArray = serialized.FindProperty("lampHeads");
            lampArray.arraySize = heads.Count;
            for (int i = 0; i < heads.Count; i++) lampArray.GetArrayElementAtIndex(i).vector3Value = heads[i];
            serialized.ApplyModifiedProperties();

            timeVolume.sharedProfile = AssetDatabase.LoadAssetAtPath<VolumeProfile>(Root + "TimeDay.asset");
            mediumVolume.enabled = false;
            atmosphere.enabled = false;
            atmosphere.enabled = true;
            atmosphere.Apply(TimeOfDay.Day);
        }

        static void FillArray(SerializedProperty array, IReadOnlyList<Object> values)
        {
            array.arraySize = values.Count;
            for (int i = 0; i < values.Count; i++) array.GetArrayElementAtIndex(i).objectReferenceValue = values[i];
        }

        static List<Vector3> LampHeads()
        {
            var heads = new List<Vector3>();
            foreach (var renderer in InScene<MeshRenderer>())
            {
                if (!renderer.name.StartsWith("Street_Lamp") || !renderer.name.EndsWith("LOD0")) continue;
                var mesh = renderer.GetComponent<MeshFilter>().sharedMesh;
                var materials = renderer.sharedMaterials;
                for (int i = 0; i < materials.Length && i < mesh.subMeshCount; i++)
                    if (materials[i] != null && materials[i].name == "WK_Lamp")
                        heads.Add(renderer.transform.TransformPoint(mesh.GetSubMesh(i).bounds.center) + Vector3.down * 0.25f);
            }
            return heads;
        }
    }
}

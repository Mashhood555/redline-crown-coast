using System;
using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

namespace Redline.EditorTools
{
    /// <summary>
    /// REDLINE/Import World Kit: sets the import settings of Assets/World/Kit, makes one URP Lit material per
    /// kit.json entry and one prefab per model (LODGroup and colliders). Safe to re-run.
    /// </summary>
    public static class WorldKitImporter
    {
        const string KitDir = "Assets/World/Kit";
        const string ModelDir = KitDir + "/Models";
        const string TextureDir = KitDir + "/Textures";
        const string MaterialDir = KitDir + "/Materials";
        public const string PrefabDir = KitDir + "/Prefabs";
        const string KitPath = KitDir + "/kit.json";
        const float AlphaCutoff = 0.4f;
        const float GlassAlpha = 0.25f;

        [Serializable] public class MaterialInfo
        {
            public string name, texture;
            public float[] color, emission;
            public float smoothness, metallic;
            public bool alphaClip, doubleSided;
        }
        [Serializable] public class ModelInfo { public string name, kind; public float width, depth, height; }
        [Serializable] public class Kit { public MaterialInfo[] materials; public ModelInfo[] models; }

        public static Kit LoadKit() => JsonUtility.FromJson<Kit>(File.ReadAllText(KitPath));
        public static GameObject LoadPrefab(string model) => AssetDatabase.LoadAssetAtPath<GameObject>($"{PrefabDir}/{model}.prefab");

        [MenuItem("REDLINE/Import World Kit")]
        public static void Import()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode)
            {
                Debug.LogError("[WorldKit] Import in Edit Mode only.");
                return;
            }
            Kit kit = LoadKit();
            MakeFolder(MaterialDir);
            MakeFolder(PrefabDir);
            ImportTextures(kit);
            Dictionary<string, Material> materials = CreateMaterials(kit);
            ImportModels(kit, materials);
            foreach (ModelInfo model in kit.models) CreatePrefab(model);
            AssetDatabase.SaveAssets();
            Debug.Log($"[WorldKit] {materials.Count} materials, {kit.models.Length} prefabs.");
        }

        static void MakeFolder(string path)
        {
            if (!AssetDatabase.IsValidFolder(path))
                AssetDatabase.CreateFolder(Path.GetDirectoryName(path).Replace('\\', '/'), Path.GetFileName(path));
        }

        // ------------------------------------------------------------------ textures

        static void ImportTextures(Kit kit)
        {
            var clipped = new HashSet<string>();
            foreach (MaterialInfo m in kit.materials)
                if (m.alphaClip) clipped.Add(m.texture);

            AssetDatabase.Refresh();
            AssetDatabase.StartAssetEditing();
            try
            {
                foreach (string file in Directory.GetFiles(TextureDir, "*.png"))
                {
                    var importer = (TextureImporter)AssetImporter.GetAtPath(file.Replace('\\', '/'));
                    string name = Path.GetFileNameWithoutExtension(file);
                    bool normal = name.EndsWith("_normal"), mask = name.EndsWith("_mask");
                    bool cutout = name.EndsWith("_color") && clipped.Contains(name.Substring(0, name.Length - 6));

                    importer.textureType = normal ? TextureImporterType.NormalMap : TextureImporterType.Default;
                    importer.sRGBTexture = !normal && !mask;
                    importer.mipmapEnabled = true;
                    importer.wrapMode = TextureWrapMode.Repeat;
                    importer.maxTextureSize = 512;
                    importer.anisoLevel = 4;
                    importer.alphaIsTransparency = cutout;
                    importer.mipMapsPreserveCoverage = cutout;
                    importer.alphaTestReferenceValue = AlphaCutoff;
                    importer.SaveAndReimport();
                }
            }
            finally { AssetDatabase.StopAssetEditing(); }
        }

        // ------------------------------------------------------------------ materials

        static Dictionary<string, Material> CreateMaterials(Kit kit)
        {
            var shader = Shader.Find("Universal Render Pipeline/Lit");
            var result = new Dictionary<string, Material>();
            foreach (MaterialInfo info in kit.materials)
            {
                string path = $"{MaterialDir}/{info.name}.mat";
                var material = AssetDatabase.LoadAssetAtPath<Material>(path);
                if (material == null) { material = new Material(shader); AssetDatabase.CreateAsset(material, path); }
                material.enableInstancing = true;
                material.SetColor("_BaseColor", new Color(info.color[0], info.color[1], info.color[2]).gamma);

                if (!string.IsNullOrEmpty(info.texture))
                {
                    Texture2D Load(string suffix) => AssetDatabase.LoadAssetAtPath<Texture2D>($"{TextureDir}/{info.texture}_{suffix}.png");
                    material.SetTexture("_BaseMap", Load("color"));
                    material.SetTexture("_BumpMap", Load("normal"));
                    material.SetTexture("_MetallicGlossMap", Load("mask"));
                    material.EnableKeyword("_NORMALMAP");
                    material.EnableKeyword("_METALLICSPECGLOSSMAP");
                    material.SetFloat("_Smoothness", 1f);   // a scale on the mask's alpha
                }
                else
                {
                    material.SetFloat("_Smoothness", info.smoothness);
                    material.SetFloat("_Metallic", info.metallic);
                }

                if (info.emission != null && info.emission.Length == 3)
                {
                    material.EnableKeyword("_EMISSION");
                    material.SetColor("_EmissionColor", new Color(info.emission[0], info.emission[1], info.emission[2]).gamma);
                    material.globalIlluminationFlags = MaterialGlobalIlluminationFlags.BakedEmissive;
                }

                if (info.alphaClip)
                {
                    material.SetFloat("_AlphaClip", 1f);
                    material.SetFloat("_Cutoff", AlphaCutoff);
                    material.EnableKeyword("_ALPHATEST_ON");
                    material.SetOverrideTag("RenderType", "TransparentCutout");
                    material.renderQueue = (int)RenderQueue.AlphaTest;
                }
                if (info.doubleSided || info.alphaClip)
                {
                    material.SetFloat("_Cull", (float)CullMode.Off);   // render face Both
                    material.doubleSidedGI = true;
                }
                if (info.name == "WK_Glass_Clear") MakeTransparent(material, GlassAlpha);
                EditorUtility.SetDirty(material);
                result[info.name] = material;
            }
            AssetDatabase.SaveAssets();
            return result;
        }

        /// <summary>Alpha-blended glass: URP Lit's transparent surface, without depth writes or a shadow.</summary>
        static void MakeTransparent(Material material, float alpha)
        {
            Color colour = material.GetColor("_BaseColor");
            colour.a = alpha;
            material.SetColor("_BaseColor", colour);
            material.SetFloat("_Surface", 1f);
            material.SetFloat("_Blend", 0f);
            material.SetFloat("_BlendModePreserveSpecular", 0f);
            material.SetFloat("_SrcBlend", (float)BlendMode.SrcAlpha);
            material.SetFloat("_DstBlend", (float)BlendMode.OneMinusSrcAlpha);
            material.SetFloat("_SrcBlendAlpha", (float)BlendMode.One);
            material.SetFloat("_DstBlendAlpha", (float)BlendMode.OneMinusSrcAlpha);
            material.SetFloat("_ZWrite", 0f);
            material.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
            material.SetOverrideTag("RenderType", "Transparent");
            material.renderQueue = (int)RenderQueue.Transparent;
            material.SetShaderPassEnabled("ShadowCaster", false);
            material.SetShaderPassEnabled("DepthOnly", false);
        }

        // ------------------------------------------------------------------ models

        static void ImportModels(Kit kit, Dictionary<string, Material> materials)
        {
            AssetDatabase.StartAssetEditing();
            try
            {
                foreach (ModelInfo model in kit.models)
                {
                    var importer = (ModelImporter)AssetImporter.GetAtPath($"{ModelDir}/{model.name}.fbx");
                    importer.globalScale = 1f;
                    importer.importNormals = ModelImporterNormals.Import;
                    importer.importTangents = ModelImporterTangents.CalculateMikk;
                    importer.importAnimation = false;
                    importer.animationType = ModelImporterAnimationType.None;
                    importer.importCameras = false;
                    importer.importLights = false;
                    importer.addCollider = false;
                    importer.materialImportMode = ModelImporterMaterialImportMode.ImportViaMaterialDescription;
                    foreach (KeyValuePair<string, Material> pair in materials)
                        importer.AddRemap(new AssetImporter.SourceAssetIdentifier(typeof(Material), pair.Key), pair.Value);
                    importer.SaveAndReimport();
                }
            }
            finally { AssetDatabase.StopAssetEditing(); }
        }

        // ------------------------------------------------------------------ prefabs

        static void CreatePrefab(ModelInfo info)
        {
            var source = AssetDatabase.LoadAssetAtPath<GameObject>($"{ModelDir}/{info.name}.fbx");
            var root = new GameObject(info.name);
            try
            {
                var lods = new Renderer[2];
                foreach (MeshFilter filter in source.GetComponentsInChildren<MeshFilter>())
                {
                    int level = filter.name.EndsWith("_LOD1") ? 1 : 0;
                    var child = new GameObject(info.name + "_LOD" + level, typeof(MeshFilter), typeof(MeshRenderer));
                    child.transform.SetParent(root.transform, false);
                    // The model root sits at the origin, so the world transform of the part is its place in the model.
                    child.transform.SetPositionAndRotation(filter.transform.position, filter.transform.rotation);
                    child.transform.localScale = filter.transform.lossyScale;
                    child.GetComponent<MeshFilter>().sharedMesh = filter.sharedMesh;
                    var renderer = child.GetComponent<MeshRenderer>();
                    renderer.sharedMaterials = filter.GetComponent<MeshRenderer>().sharedMaterials;
                    bool small = info.kind == "prop" && info.name != "Billboard" || info.name.StartsWith("Bush");
                    renderer.shadowCastingMode = small || level == 1 && info.kind == "tree" ? ShadowCastingMode.Off : ShadowCastingMode.On;
                    lods[level] = renderer;
                }
                if (lods[0] == null || lods[1] == null) throw new InvalidDataException(info.name + " lacks _LOD0 or _LOD1");

                AddLodGroup(root, info, lods);
                AddColliders(root, info, lods);
                PrefabUtility.SaveAsPrefabAsset(root, $"{PrefabDir}/{info.name}.prefab");
            }
            finally { UnityEngine.Object.DestroyImmediate(root); }
        }

        /// <summary>Distances in metres at which a model drops to LOD1 and disappears (0 = never).</summary>
        static void LodDistances(ModelInfo info, out float lod1, out float cull)
        {
            if (info.kind == "building") { lod1 = 220f; cull = 0f; }
            else if (info.name.StartsWith("Container")) { lod1 = 120f; cull = 800f; }
            else if (info.kind == "industrial") { lod1 = 250f; cull = 0f; }
            else if (info.kind == "rock") { lod1 = 250f; cull = 450f; }   // LOD1 is very coarse
            else if (info.name.StartsWith("Bush")) { lod1 = 45f; cull = 180f; }
            else if (info.kind == "tree") { lod1 = 70f; cull = 0f; }          // the terrain's tree distance ends them
            else if (info.name == "Billboard") { lod1 = 150f; cull = 700f; }
            else { lod1 = 60f; cull = 250f; }
        }

        static void AddLodGroup(GameObject root, ModelInfo info, Renderer[] lods)
        {
            var group = root.AddComponent<LODGroup>();
            group.fadeMode = info.kind == "tree" ? LODFadeMode.CrossFade : LODFadeMode.None;
            group.animateCrossFading = group.fadeMode == LODFadeMode.CrossFade;
            group.SetLODs(new[] { new LOD(0.5f, new[] { lods[0] }), new LOD(0.0001f, new[] { lods[1] }) });
            group.RecalculateBounds();

            // Screen-relative heights for a 60 degree vertical field of view and the active LOD bias.
            float scale = group.size * QualitySettings.lodBias / (2f * Mathf.Tan(30f * Mathf.Deg2Rad));
            LodDistances(info, out float lod1, out float cull);
            float first = Mathf.Min(0.99f, scale / lod1);
            float last = cull > 0f ? scale / cull : 0.0001f;
            group.SetLODs(new[] { new LOD(first, new[] { lods[0] }), new LOD(Mathf.Min(last, first * 0.9f), new[] { lods[1] }) });
        }

        // ------------------------------------------------------------------ colliders

        static void AddColliders(GameObject root, ModelInfo info, Renderer[] lods)
        {
            Mesh mesh = lods[0].GetComponent<MeshFilter>().sharedMesh;
            var points = new List<Vector3>();
            foreach (Vector3 v in mesh.vertices) points.Add(lods[0].transform.TransformPoint(v));

            if (info.name == "Harbour_Crane")
            {
                // Legs only: what stands near the ground, one box in each quarter.
                for (int x = -1; x <= 1; x += 2)
                    for (int z = -1; z <= 1; z += 2)
                        Pole(root, points.FindAll(p => p.y > -0.5f && p.y < 1.5f && p.x * x > 0f && p.z * z > 0f), 10f, info.name);
            }
            else if (info.name == "Billboard")
            {
                for (int x = -1; x <= 1; x += 2)
                    Pole(root, points.FindAll(p => p.y < 1f && p.x * x > 0f), info.height * 0.5f, info.name);
            }
            else if (info.name == "Street_Lamp") Capsule(root, Vector3.zero, 0.15f, info.height - 0.5f);
            else if (info.name == "Chimney") Capsule(root, Vector3.zero, info.width * 0.45f, info.height);
            else if (info.kind == "building" || info.kind == "industrial" || info.name == "Stone_Wall" || info.name == "Bus_Shelter")
            {
                var box = root.AddComponent<BoxCollider>();
                box.center = new Vector3(0f, info.height * 0.5f, 0f);
                box.size = new Vector3(info.width, info.height, info.depth);
            }
            else if (info.kind == "tree" && !info.name.StartsWith("Bush"))
            {
                // Trunk only: the bark vertices near the ground.
                var trunk = new List<Vector3>();
                Material[] materials = lods[0].sharedMaterials;
                Vector3[] vertices = mesh.vertices;
                for (int s = 0; s < mesh.subMeshCount; s++)
                {
                    if (!materials[s].name.StartsWith("WK_Bark")) continue;
                    foreach (int i in mesh.GetIndices(s))
                    {
                        Vector3 p = lods[0].transform.TransformPoint(vertices[i]);
                        if (p.y < 1.5f) trunk.Add(p);
                    }
                }
                if (trunk.Count == 0) throw new InvalidDataException(info.name + " has no trunk vertices");
                Bounds b = BoundsOf(trunk);
                float radius = Mathf.Clamp(Mathf.Max(b.extents.x, b.extents.z), 0.15f, 0.8f);
                Capsule(root, new Vector3(b.center.x, 0f, b.center.z), radius, Mathf.Min(info.height * 0.6f, 5f));
            }
            else if (info.kind == "rock")
            {
                var collider = root.AddComponent<MeshCollider>();
                collider.sharedMesh = lods[1].GetComponent<MeshFilter>().sharedMesh;
                collider.convex = true;
                // The collider lives on the root, so the part must not be turned or scaled inside the model.
                if (Quaternion.Angle(lods[1].transform.localRotation, Quaternion.identity) > 0.1f)
                    throw new InvalidDataException(info.name + " is rotated inside its model; the rock collider would be wrong");
            }
        }

        static Bounds BoundsOf(List<Vector3> points)
        {
            var bounds = new Bounds(points[0], Vector3.zero);
            foreach (Vector3 p in points) bounds.Encapsulate(p);
            return bounds;
        }

        static void Pole(GameObject root, List<Vector3> foot, float height, string model)
        {
            if (foot.Count == 0) throw new InvalidDataException(model + ": no vertices where a leg was expected");
            Bounds b = BoundsOf(foot);
            var box = root.AddComponent<BoxCollider>();
            box.center = new Vector3(b.center.x, height * 0.5f, b.center.z);
            box.size = new Vector3(Mathf.Max(0.25f, b.size.x), height, Mathf.Max(0.25f, b.size.z));
        }

        static void Capsule(GameObject root, Vector3 foot, float radius, float height)
        {
            var capsule = root.AddComponent<CapsuleCollider>();
            capsule.radius = radius;
            capsule.height = height + radius * 2f;
            capsule.center = foot + Vector3.up * (height * 0.5f);
        }
    }
}

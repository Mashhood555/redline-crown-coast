using System.Collections.Generic;
using System.IO;
using Redline.World;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.SceneManagement;

namespace Redline.EditorTools
{
    /// <summary>
    /// REDLINE/Dress Crown Coast: fills the built world with the kit. Scene objects go under the "Dressing" root,
    /// trees and grass into the terrain data, generated assets into Assets/World/Dressing. All are replaced on a
    /// re-run, and REDLINE/Build Crown Coast runs this again after it has rebuilt the terrain.
    /// </summary>
    public static partial class CrownCoastGenerator
    {
        public const string DressingName = "Dressing";
        const string DressingDir = "Assets/World/Dressing";
        const float BloomClamp = 8f;
        const float CellSize = 250f;
        const float TreeDistance = 700f;
        const int DetailRes = 1024;
        const string GrassShaderPath = "Assets/Materials/World/Grass.shader";
        static Terrain currentTerrain;

        [MenuItem("REDLINE/Dress Crown Coast")]
        public static void Dress()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode)
            {
                Debug.LogError("[CrownCoast] Dress in Edit Mode only.");
                return;
            }
            if (!OpenScene()) return;
            Scene scene = SceneManager.GetActiveScene();
            Terrain terrain = null;
            foreach (GameObject root in scene.GetRootGameObjects())
                if (root.name == RootName) terrain = root.GetComponentInChildren<Terrain>();
            if (terrain == null)
            {
                Debug.LogError("[CrownCoast] No terrain. Run REDLINE/Build Crown Coast first.");
                return;
            }
            layout = WorldLayout.Parse(File.ReadAllText(WorldLayout.JsonPath));
            paths.Clear();
            for (int r = 0; r < layout.roads.Length; r++) paths.Add(new Path(r));

            BuildDressing(terrain);
            EditorSceneManager.MarkSceneDirty(scene);
            EditorSceneManager.SaveScene(scene);
            AssetDatabase.SaveAssets();
        }

        static void RemoveDressing()
        {
            foreach (GameObject existing in SceneManager.GetActiveScene().GetRootGameObjects())
                if (existing.name == DressingName) Object.DestroyImmediate(existing);
        }

        static void BuildDressing(Terrain terrain)
        {
            WorldKitImporter.Kit kit = WorldKitImporter.LoadKit();
            WorldPlacement placement = WorldPlacement.Parse(File.ReadAllText(WorldPlacement.JsonPath));
            var prefabs = new GameObject[placement.models.Length];
            var isTree = new bool[placement.models.Length];
            for (int i = 0; i < prefabs.Length; i++)
            {
                prefabs[i] = WorldKitImporter.LoadPrefab(placement.models[i]);
                if (prefabs[i] == null)
                {
                    Debug.LogError($"[CrownCoast] No prefab for {placement.models[i]}. Run REDLINE/Import World Kit first.");
                    return;
                }
                isTree[i] = System.Array.Find(kit.models, m => m.name == placement.models[i]).kind == "tree";
            }

            RemoveDressing();
            AssetDatabase.DeleteAsset(DressingDir);
            AssetDatabase.CreateFolder("Assets/World", "Dressing");
            Transform root = Group(DressingName, null);

            PlantTrees(terrain, placement, prefabs, isTree);
            PlaceObjects(Group("Objects", root), terrain, placement, prefabs, isTree);
            BuildSlabs(Group("Slabs", root), placement);
            BuildGrass(terrain, placement);
            terrain.Flush();
            EditorUtility.SetDirty(terrain.terrainData);
            BuildLook(Group("Look", root));
            Debug.Log($"[CrownCoast] Dressed: {placement.Count} items, {placement.slabs.Length} slabs.");
        }

        // ------------------------------------------------------------------ objects and trees

        static void PlantTrees(Terrain terrain, WorldPlacement placement, GameObject[] prefabs, bool[] isTree)
        {
            var prototypes = new List<TreePrototype>();
            var index = new int[prefabs.Length];
            for (int i = 0; i < prefabs.Length; i++)
                if (isTree[i])
                {
                    index[i] = prototypes.Count;
                    prototypes.Add(new TreePrototype { prefab = prefabs[i] });
                }

            TerrainData data = terrain.terrainData;
            data.treeInstances = new TreeInstance[0];
            data.treePrototypes = prototypes.ToArray();
            data.RefreshPrototypes();

            var trees = new List<TreeInstance>();
            Vector3 origin = terrain.transform.position, size = data.size;
            float[] v = placement.items;
            for (int i = 0; i < v.Length; i += WorldPlacement.Fields)
            {
                int model = (int)v[i];
                if (!isTree[model]) continue;
                trees.Add(new TreeInstance
                {
                    prototypeIndex = index[model],
                    position = new Vector3((v[i + 1] - origin.x) / size.x, (v[i + 2] - origin.y) / size.y, (v[i + 3] - origin.z) / size.z),
                    rotation = v[i + 4] * Mathf.Deg2Rad,
                    widthScale = v[i + 5],
                    heightScale = v[i + 5],
                    color = Color.white,
                    lightmapColor = Color.white,
                });
            }
            data.SetTreeInstances(trees.ToArray(), false);   // the data's heights, also for trees on slabs

            terrain.drawTreesAndFoliage = true;
            terrain.treeDistance = TreeDistance;
            terrain.treeCrossFadeLength = 25f;
            terrain.treeBillboardDistance = TreeDistance;
            var collider = new SerializedObject(terrain.GetComponent<TerrainCollider>());
            collider.FindProperty("m_EnableTreeColliders").boolValue = true;
            collider.ApplyModifiedPropertiesWithoutUndo();
        }

        static void PlaceObjects(Transform parent, Terrain terrain, WorldPlacement placement, GameObject[] prefabs, bool[] isTree)
        {
            var cells = new Dictionary<Vector2Int, Transform>();
            float[] v = placement.items;
            for (int i = 0; i < v.Length; i += WorldPlacement.Fields)
            {
                int model = (int)v[i];
                if (isTree[model]) continue;
                var cell = new Vector2Int(Mathf.FloorToInt(v[i + 1] / CellSize), Mathf.FloorToInt(v[i + 3] / CellSize));
                if (!cells.TryGetValue(cell, out Transform group)) cells[cell] = group = Group($"Cell_{cell.x}_{cell.y}", parent);

                var go = (GameObject)PrefabUtility.InstantiatePrefab(prefabs[model], group);
                Quaternion rotation = Quaternion.Euler(0f, v[i + 4], 0f);
                // Rocks lie on the slope; upright, their downhill half hangs in the air on the mountain sides.
                if (placement.models[model].StartsWith("Rock"))
                    rotation = Quaternion.FromToRotation(Vector3.up,
                        terrain.terrainData.GetInterpolatedNormal(v[i + 1] / layout.size, v[i + 3] / layout.size)) * rotation;
                go.transform.SetPositionAndRotation(new Vector3(v[i + 1], v[i + 2], v[i + 3]), rotation);
                go.transform.localScale = Vector3.one * v[i + 5];
                foreach (Transform t in go.GetComponentsInChildren<Transform>())
                    GameObjectUtility.SetStaticEditorFlags(t.gameObject, StaticEditorFlags.BatchingStatic | StaticEditorFlags.ReflectionProbeStatic);
            }
        }

        // ------------------------------------------------------------------ paving slabs

        /// <summary>
        /// Each slab is built as strips along x, so that an edge can be pulled back where a road's shoulder reaches
        /// into the data's rectangle (the waterfront road slants, and Industrial Road cuts two corners).
        /// </summary>
        static void BuildSlabs(Transform parent, WorldPlacement placement)
        {
            var container = new Mesh { name = "Slabs" };
            AssetDatabase.CreateAsset(container, DressingDir + "/Slabs.asset");
            var trimmed = new List<string>();
            int n = 0;
            foreach (WorldPlacement.Slab slab in placement.slabs)
            {
                var material = AssetDatabase.LoadAssetAtPath<Material>($"Assets/World/Kit/Materials/{slab.material}.mat");
                var centre = new Vector3(slab.x, slab.top - slab.height * 0.5f, slab.z);
                float hx = slab.width * 0.5f, hz = slab.depth * 0.5f, hy = slab.height * 0.5f;

                // Sides first: a road running along the west or east edge moves that whole edge. The ends are left
                // out, because a road passing a corner is dealt with strip by strip below.
                float west = -hx, east = hx;
                for (float z = -hz + 20f; z <= hz - 20f; z += 2f)
                {
                    while (west < 0f && OnRoad(slab.x + west, slab.z + z)) west += 0.05f;
                    while (east > 0f && OnRoad(slab.x + east, slab.z + z)) east -= 0.05f;
                }

                int columns = Mathf.CeilToInt((east - west) / 2f);
                var x = new float[columns + 1];
                var low = new float[columns + 1];
                var high = new float[columns + 1];
                float cut = Mathf.Max(west + hx, hx - east);
                for (int i = 0; i <= columns; i++)
                {
                    x[i] = Mathf.Lerp(west, east, i / (float)columns);
                    low[i] = -hz;
                    high[i] = hz;
                    while (low[i] < 0f && OnRoad(slab.x + x[i], slab.z + low[i])) low[i] += 0.1f;
                    while (high[i] > 0f && OnRoad(slab.x + x[i], slab.z + high[i])) high[i] -= 0.1f;
                    cut = Mathf.Max(cut, low[i] + hz, hz - high[i]);
                }
                if (cut > 0f) trimmed.Add($"slab {n} at ({slab.x:F0}, {slab.z:F0}) by up to {cut:F1} m");

                // The paving repeats every 6 m of world distance.
                var builder = new MeshBuilder();
                void Face(Vector3 a, Vector3 b, Vector3 c, Vector3 d, Vector3 normal)
                {
                    int V(Vector3 p)
                    {
                        Vector3 w = p + centre;
                        Vector2 uv = Mathf.Abs(normal.y) > 0.5f ? new Vector2(w.x, w.z)
                                   : new Vector2(Mathf.Abs(normal.x) > Mathf.Abs(normal.z) ? w.z : w.x, w.y);
                        return builder.Vertex(p, normal, uv / 6f);
                    }
                    builder.Quad(material, V(a), V(b), V(c), V(d));
                }
                Vector3 Top(int i, float z) => new Vector3(x[i], hy, z);
                Vector3 Foot(int i, float z) => new Vector3(x[i], -hy, z);
                for (int i = 0; i < columns; i++)
                {
                    Face(Top(i, low[i]), Top(i, high[i]), Top(i + 1, high[i + 1]), Top(i + 1, low[i + 1]), Vector3.up);
                    Vector3 south = new Vector3(low[i + 1] - low[i], 0f, x[i] - x[i + 1]).normalized;
                    Face(Foot(i, low[i]), Top(i, low[i]), Top(i + 1, low[i + 1]), Foot(i + 1, low[i + 1]), south);
                    Vector3 north = new Vector3(high[i] - high[i + 1], 0f, x[i + 1] - x[i]).normalized;
                    Face(Foot(i + 1, high[i + 1]), Top(i + 1, high[i + 1]), Top(i, high[i]), Foot(i, high[i]), north);
                }
                Face(Foot(0, high[0]), Top(0, high[0]), Top(0, low[0]), Foot(0, low[0]), Vector3.left);
                Face(Foot(columns, low[columns]), Top(columns, low[columns]), Top(columns, high[columns]), Foot(columns, high[columns]), Vector3.right);

                Mesh mesh = builder.ToMesh("Slab_" + n);
                mesh.RecalculateTangents();
                AssetDatabase.AddObjectToAsset(mesh, container);

                var go = new GameObject("Slab_" + n++, typeof(MeshFilter), typeof(MeshRenderer), typeof(MeshCollider), typeof(DrivingSurface));
                go.transform.SetParent(parent, false);
                go.transform.position = centre;
                go.GetComponent<MeshFilter>().sharedMesh = mesh;
                var renderer = go.GetComponent<MeshRenderer>();
                renderer.sharedMaterial = material;
                renderer.shadowCastingMode = ShadowCastingMode.Off;
                go.GetComponent<MeshCollider>().sharedMesh = mesh;
                go.GetComponent<DrivingSurface>().type = SurfaceType.Asphalt;
                GameObjectUtility.SetStaticEditorFlags(go, StaticEditorFlags.BatchingStatic | StaticEditorFlags.ReflectionProbeStatic);
            }
            if (trimmed.Count > 0) Debug.Log("[CrownCoast] Paving trimmed back from the road shoulder: " + string.Join("; ", trimmed));
        }

        static bool OnRoad(float x, float z)
        {
            var q = new Vector3(x, 0f, z);
            foreach (WorldLayout.Road road in layout.roads)
            {
                road.Closest(q, out _, out float distance);
                if (distance < road.HalfWidth + ShoulderWidth + 0.02f) return true;
            }
            return false;
        }

        // ------------------------------------------------------------------ grass

        /// <summary>A clump of thin opaque triangle blades: cheaper on a tile-based GPU than cut-out cards.</summary>
        static GameObject GrassClump()
        {
            var random = new System.Random(5);
            var vertices = new List<Vector3>();
            var uv = new List<Vector2>();
            var triangles = new List<int>();
            for (int i = 0; i < 22; i++)
            {
                float turn = (float)random.NextDouble() * Mathf.PI * 2f, out_ = (float)random.NextDouble() * 0.55f;
                var foot = new Vector3(Mathf.Cos(turn) * out_, -0.03f, Mathf.Sin(turn) * out_);
                float face = (float)random.NextDouble() * Mathf.PI * 2f, height = 0.2f + (float)random.NextDouble() * 0.09f;
                var side = new Vector3(Mathf.Cos(face), 0f, Mathf.Sin(face)) * 0.011f;
                var lean = new Vector3(foot.x, 0f, foot.z) * 0.25f;
                int first = vertices.Count;
                vertices.Add(foot - side);
                vertices.Add(foot + side);
                vertices.Add(foot + lean + Vector3.up * height);
                uv.Add(Vector2.zero);
                uv.Add(Vector2.zero);
                uv.Add(Vector2.right);
                triangles.AddRange(new[] { first, first + 2, first + 1 });
            }
            var mesh = new Mesh { name = "GrassClump" };
            mesh.SetVertices(vertices);
            mesh.SetUVs(0, uv);
            mesh.SetTriangles(triangles, 0);
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();
            AssetDatabase.CreateAsset(mesh, DressingDir + "/GrassClump.asset");

            var material = new Material(AssetDatabase.LoadAssetAtPath<Shader>(GrassShaderPath)) { enableInstancing = true };
            material.SetColor("_BaseColor", GroundColour());
            material.SetColor("_TipColor", GroundColour() * 1.18f);
            AssetDatabase.CreateAsset(material, DressingDir + "/Grass.mat");

            var go = new GameObject("GrassClump", typeof(MeshFilter), typeof(MeshRenderer));
            go.GetComponent<MeshFilter>().sharedMesh = mesh;
            var renderer = go.GetComponent<MeshRenderer>();
            renderer.sharedMaterial = material;
            renderer.shadowCastingMode = ShadowCastingMode.Off;
            GameObject prefab = PrefabUtility.SaveAsPrefabAsset(go, DressingDir + "/GrassClump.prefab");
            Object.DestroyImmediate(go);
            return prefab;
        }

        /// <summary>The average colour of the two grassy terrain layers, so the blades grow out of the ground's own colour.</summary>
        static Color GroundColour()
        {
            TerrainLayer[] layers = currentTerrain.terrainData.terrainLayers;
            Color sum = Color.black;
            for (int i = 0; i < 2; i++)
            {
                Texture2D texture = layers[i].diffuseTexture;
                // Through a render texture, because the layer textures are not CPU-readable.
                var small = RenderTexture.GetTemporary(1, 1, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
                Graphics.Blit(texture, small);
                var pixel = new Texture2D(1, 1, TextureFormat.RGBA32, false);
                RenderTexture previous = RenderTexture.active;
                RenderTexture.active = small;
                pixel.ReadPixels(new Rect(0f, 0f, 1f, 1f), 0, 0);
                RenderTexture.active = previous;
                RenderTexture.ReleaseTemporary(small);
                sum += pixel.GetPixel(0, 0) * 0.5f;
                Object.DestroyImmediate(pixel);
            }
            sum.a = 1f;
            return sum;
        }

        /// <summary>Short grass in a band beside the roads, on grassy ground only, never on asphalt, shoulders or slabs.</summary>
        static void BuildGrass(Terrain terrain, WorldPlacement placement)
        {
            const float near = 3.5f, far = 22f;
            const int most = 7;
            TerrainData data = terrain.terrainData;
            currentTerrain = terrain;
            float cell = layout.size / DetailRes;

            var edge = new float[DetailRes, DetailRes];   // distance to the nearest asphalt edge
            for (int z = 0; z < DetailRes; z++)
                for (int x = 0; x < DetailRes; x++) edge[z, x] = float.MaxValue;
            foreach (Path path in paths)
            {
                float hw = path.Road.HalfWidth;
                int reach = Mathf.CeilToInt((hw + far) / cell);
                foreach (Vector3 p in path.P)
                {
                    int cx = (int)(p.x / cell), cz = (int)(p.z / cell);
                    for (int z = Mathf.Max(0, cz - reach); z <= Mathf.Min(DetailRes - 1, cz + reach); z++)
                        for (int x = Mathf.Max(0, cx - reach); x <= Mathf.Min(DetailRes - 1, cx + reach); x++)
                        {
                            float dx = (x + 0.5f) * cell - p.x, dz = (z + 0.5f) * cell - p.z;
                            edge[z, x] = Mathf.Min(edge[z, x], Mathf.Sqrt(dx * dx + dz * dz) - hw);
                        }
                }
            }

            float[,,] splat = data.GetAlphamaps(0, 0, data.alphamapWidth, data.alphamapHeight);
            var random = new System.Random(3);
            var map = new int[DetailRes, DetailRes];
            for (int z = 0; z < DetailRes; z++)
                for (int x = 0; x < DetailRes; x++)
                {
                    float e = edge[z, x];
                    if (e < near || e > far) continue;
                    float u = (x + 0.5f) / DetailRes, w = (z + 0.5f) / DetailRes;
                    int ax = (int)(u * data.alphamapWidth), az = (int)(w * data.alphamapHeight);
                    if (splat[az, ax, 0] + splat[az, ax, 1] < 0.7f) continue;
                    if (data.GetInterpolatedHeight(u, w) + terrain.transform.position.y < 3f) continue;

                    float wx = u * layout.size, wz = w * layout.size;
                    bool paved = false;
                    foreach (WorldPlacement.Slab s in placement.slabs)
                        paved |= Mathf.Abs(wx - s.x) < s.width * 0.5f + cell && Mathf.Abs(wz - s.z) < s.depth * 0.5f + cell;
                    if (paved) continue;
                    map[z, x] = Mathf.RoundToInt(most * (1f - Mathf.InverseLerp(12f, far, e)) * (0.5f + (float)random.NextDouble() * 0.5f));
                }

            data.SetDetailResolution(DetailRes, 32);
            data.SetDetailScatterMode(DetailScatterMode.InstanceCountMode);
            data.detailPrototypes = new[]
            {
                new DetailPrototype
                {
                    prototype = GrassClump(), usePrototypeMesh = true, useInstancing = true, renderMode = DetailRenderMode.VertexLit,
                    minWidth = 0.85f, maxWidth = 1.2f, minHeight = 0.85f, maxHeight = 1.2f,
                    healthyColor = Color.white, dryColor = Color.white, noiseSpread = 0.3f, positionJitter = 1f, alignToGround = 1f,
                }
            };
            data.RefreshPrototypes();
            data.SetDetailLayer(0, 0, 0, map);
            terrain.detailObjectDistance = 70f;
            terrain.detailObjectDensity = 1f;
        }

        // ------------------------------------------------------------------ light

        /// <summary>Post-processing over the camera's speed-blur volume, and reflections for sky, city, highway and mountain.</summary>
        static void BuildLook(Transform parent)
        {
            var profile = ScriptableObject.CreateInstance<VolumeProfile>();
            AssetDatabase.CreateAsset(profile, DressingDir + "/CrownCoastLook.asset");
            var bloom = profile.Add<Bloom>();
            bloom.intensity.Override(0.3f);
            bloom.threshold.Override(1.05f);
            bloom.scatter.Override(0.6f);
            bloom.clamp.Override(BloomClamp);   // safety net: one bad or very bright pixel cannot flood the screen
            profile.Add<Tonemapping>().mode.Override(TonemappingMode.Neutral);
            var grade = profile.Add<ColorAdjustments>();
            grade.postExposure.Override(0.15f);
            grade.contrast.Override(8f);
            grade.saturation.Override(8f);
            profile.Add<WhiteBalance>().temperature.Override(8f);
            foreach (VolumeComponent component in profile.components) AssetDatabase.AddObjectToAsset(component, profile);

            var volume = Group("PostVolume", parent).gameObject.AddComponent<Volume>();
            volume.isGlobal = true;
            volume.priority = 11f;   // above SpeedBlurVolume, which switches bloom and tonemapping off; motion blur stays its
            volume.sharedProfile = profile;

            // The sky alone is the default reflection, so nothing outside a probe reflects black.
            RenderSettings.defaultReflectionMode = DefaultReflectionMode.Custom;
            ReflectionProbe sky = Probe(parent, "Sky", new Vector3(layout.size * 0.5f, 800f, layout.size * 0.5f), Vector3.one, 0);
            RenderSettings.customReflectionTexture = sky.customBakedTexture;
            Object.DestroyImmediate(sky.gameObject);

            Probe(parent, "City", new Vector3(1300f, 25f, 530f), new Vector3(780f, 300f, 720f), ~0);
            Probe(parent, "Highway", new Vector3(2150f, 30f, 1300f), new Vector3(500f, 300f, 1900f), ~0);
            Probe(parent, "Mountain", new Vector3(1100f, 170f, 1900f), new Vector3(1900f, 500f, 1100f), ~0);
        }

        static ReflectionProbe Probe(Transform parent, string name, Vector3 position, Vector3 size, int mask)
        {
            Transform t = Group("Probe_" + name, parent);
            t.position = position;
            var probe = t.gameObject.AddComponent<ReflectionProbe>();
            probe.mode = ReflectionProbeMode.Custom;
            probe.size = size;
            probe.blendDistance = 60f;
            probe.resolution = 128;
            probe.hdr = true;
            probe.cullingMask = mask;
            probe.farClipPlane = 2500f;
            probe.shadowDistance = 100f;

            string path = $"{DressingDir}/Reflection_{name}.exr";
            if (!Lightmapping.BakeReflectionProbe(probe, path)) Debug.LogError("[CrownCoast] Reflection bake failed: " + name);
            AssetDatabase.ImportAsset(path);
            probe.customBakedTexture = AssetDatabase.LoadAssetAtPath<Texture>(path);
            return probe;
        }
    }
}

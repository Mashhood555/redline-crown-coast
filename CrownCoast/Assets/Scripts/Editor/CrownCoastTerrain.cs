using System.IO;
using Redline.World;
using UnityEditor;
using UnityEngine;

namespace Redline.EditorTools
{
    public static partial class CrownCoastGenerator
    {
        const int HeightRes = 2049, SplatRes = 1024;
        const float TerrainHeight = 320f, TerrainBase = -20f;

        static Terrain BuildTerrain(Transform parent)
        {
            byte[] raw = File.ReadAllBytes(HeightPath);
            var heights = new float[HeightRes, HeightRes];
            for (int z = 0; z < HeightRes; z++)
                for (int x = 0; x < HeightRes; x++)
                {
                    int i = (z * HeightRes + x) * 2;
                    heights[z, x] = (raw[i] | raw[i + 1] << 8) / 65535f;
                }

            var data = new TerrainData { heightmapResolution = HeightRes, alphamapResolution = SplatRes, baseMapResolution = 1024 };
            data.size = new Vector3(layout.size, TerrainHeight, layout.size);
            CarveUnderRoads(heights);
            data.SetHeights(0, 0, heights);
            AssetDatabase.CreateAsset(data, OutputDir + "/CrownCoastTerrain.asset");

            data.terrainLayers = new[]
            {
                Layer("Grass", new Color(0.24f, 0.33f, 0.12f), new Color(0.37f, 0.45f, 0.18f), 24, 7f, 1),
                Layer("DryGrass", new Color(0.50f, 0.42f, 0.22f), new Color(0.68f, 0.59f, 0.34f), 32, 6f, 2),
                Layer("Rock", new Color(0.34f, 0.30f, 0.26f), new Color(0.62f, 0.57f, 0.49f), 12, 22f, 3),
                Layer("Sand", new Color(0.72f, 0.61f, 0.42f), new Color(0.86f, 0.77f, 0.57f), 64, 5f, 4),
            };
            data.SetAlphamaps(0, 0, Paint(data));

            GameObject go = Terrain.CreateTerrainGameObject(data);
            go.name = "Terrain";
            go.transform.SetParent(parent, false);
            go.transform.position = new Vector3(0f, TerrainBase, 0f);
            go.AddComponent<DrivingSurface>().type = SurfaceType.Grass;
            var terrain = go.GetComponent<Terrain>();
            terrain.heightmapPixelError = 3f;   // at 5 distant ground swallowed stretches of road
            terrain.drawInstanced = true;
            terrain.basemapDistance = 700f;
            return terrain;
        }

        /// <summary>
        /// Keeps the ground under every road: 13 cm below the surface near the edges, 40 cm below the middle so that
        /// distant terrain detail levels do not show through. The data file itself is not changed.
        /// </summary>
        static void CarveUnderRoads(float[,] heights)
        {
            const float edgeDepth = 0.13f, middleDepth = 0.4f;
            float cell = layout.size / (HeightRes - 1);
            for (int r = 0; r < layout.roads.Length; r++)
            {
                var path = new Path(r);
                float hw = path.Road.HalfWidth, reach = hw + ShoulderWidth + cell;
                for (int i = 0; i < path.Segments; i++)
                {
                    Vector3 a = path.P[i], b = path.P[i + 1];
                    Vector2 ab = new Vector2(b.x - a.x, b.z - a.z);
                    float length = ab.magnitude;
                    int x0 = Mathf.Max(0, Mathf.FloorToInt((Mathf.Min(a.x, b.x) - reach) / cell));
                    int x1 = Mathf.Min(HeightRes - 1, Mathf.CeilToInt((Mathf.Max(a.x, b.x) + reach) / cell));
                    int z0 = Mathf.Max(0, Mathf.FloorToInt((Mathf.Min(a.z, b.z) - reach) / cell));
                    int z1 = Mathf.Min(HeightRes - 1, Mathf.CeilToInt((Mathf.Max(a.z, b.z) + reach) / cell));
                    for (int z = z0; z <= z1; z++)
                        for (int x = x0; x <= x1; x++)
                        {
                            var q = new Vector3(x * cell, 0f, z * cell);
                            var aq = new Vector2(q.x - a.x, q.z - a.z);
                            float along = Vector2.Dot(aq, ab) / length;
                            // Only the segment beside the point counts, or a slope would carve too deep.
                            if (along < -1f || along > length + 1f) continue;
                            float t = Mathf.Clamp01(along / length);
                            float side = (aq - ab * t).magnitude;
                            if (side > reach) continue;
                            float depth = side < hw - 1.5f ? middleDepth : edgeDepth;
                            float limit = (layout.SurfaceHeight(r, q, Mathf.Lerp(a.y, b.y, t)) - depth - TerrainBase) / TerrainHeight;
                            if (heights[z, x] > limit) heights[z, x] = limit;
                        }
                }
            }
        }

        /// <summary>Grass and dry grass patches, a dry strip beside roads, sand by the sea, rock on steep or high ground.</summary>
        static float[,,] Paint(TerrainData data)
        {
            float cell = layout.size / SplatRes;
            var edge = new float[SplatRes, SplatRes];   // distance to the nearest road edge (m)
            for (int z = 0; z < SplatRes; z++)
                for (int x = 0; x < SplatRes; x++) edge[z, x] = 100f;

            const float reach = 12f;
            foreach (WorldLayout.Road road in layout.roads)
                for (int s = 0; s < road.Segments; s++)
                    for (int k = 0; k < 2; k++)
                    {
                        Vector3 p = Vector3.Lerp(road.P[s], road.P[(s + 1) % road.P.Length], k * 0.5f);
                        int r = Mathf.CeilToInt((road.HalfWidth + reach) / cell);
                        int cx = (int)(p.x / cell), cz = (int)(p.z / cell);
                        for (int z = Mathf.Max(0, cz - r); z <= Mathf.Min(SplatRes - 1, cz + r); z++)
                            for (int x = Mathf.Max(0, cx - r); x <= Mathf.Min(SplatRes - 1, cx + r); x++)
                            {
                                float dx = (x + 0.5f) * cell - p.x, dz = (z + 0.5f) * cell - p.z;
                                edge[z, x] = Mathf.Min(edge[z, x], Mathf.Sqrt(dx * dx + dz * dz) - road.HalfWidth);
                            }
                    }

            var maps = new float[SplatRes, SplatRes, 4];
            for (int z = 0; z < SplatRes; z++)
                for (int x = 0; x < SplatRes; x++)
                {
                    float u = (x + 0.5f) / SplatRes, v = (z + 0.5f) / SplatRes;
                    float h = data.GetInterpolatedHeight(u, v) + TerrainBase;
                    float slope = data.GetSteepness(u, v);
                    float wx = u * layout.size, wz = v * layout.size;
                    float big = Mathf.PerlinNoise(wx / 140f, wz / 140f), small = Mathf.PerlinNoise(wx / 23f + 50f, wz / 23f);
                    float jitter = (small - 0.5f) * 2f;

                    float dry = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.42f, 0.72f, big + 0.12f * jitter));
                    dry = Mathf.Max(dry, 1f - Mathf.InverseLerp(2.5f, 7f, edge[z, x] + 2f * jitter));
                    float rock = Mathf.Max(Mathf.InverseLerp(27f, 39f, slope + 4f * jitter), Mathf.InverseLerp(105f, 145f, h + 14f * jitter));
                    float sand = 1f - Mathf.InverseLerp(2.2f, 4f, h + 0.6f * jitter);
                    // Sand belongs to the shore, not to the verge of a road that happens to be low.
                    sand *= Mathf.InverseLerp(1f, 4f, edge[z, x]);

                    rock *= 1f - sand;
                    float rest = Mathf.Max(0f, 1f - rock - sand);
                    maps[z, x, 0] = rest * (1f - dry);
                    maps[z, x, 1] = rest * dry;
                    maps[z, x, 2] = rock;
                    maps[z, x, 3] = sand;
                }
            return maps;
        }

        static TerrainLayer Layer(string name, Color dark, Color light, int cells, float tile, int seed)
        {
            var layer = new TerrainLayer
            {
                diffuseTexture = NoiseTexture(name, dark, light, cells, seed),
                tileSize = new Vector2(tile, tile),
                smoothness = 0f,
                metallic = 0f,
            };
            AssetDatabase.CreateAsset(layer, $"{OutputDir}/{name}.terrainlayer");
            return layer;
        }

        /// <summary>A small seamless texture: soft patches at two scales plus fine grain.</summary>
        static Texture2D NoiseTexture(string name, Color dark, Color light, int cells, int seed)
        {
            const int size = 256;
            var random = new System.Random(seed);
            var coarse = new float[cells * cells];
            var fine = new float[cells * cells * 16];
            for (int i = 0; i < coarse.Length; i++) coarse[i] = (float)random.NextDouble();
            for (int i = 0; i < fine.Length; i++) fine[i] = (float)random.NextDouble();

            float Sample(float[] grid, int n, int x, int y)
            {
                float fx = x * n / (float)size, fy = y * n / (float)size;
                int x0 = (int)fx % n, y0 = (int)fy % n, x1 = (x0 + 1) % n, y1 = (y0 + 1) % n;
                float tx = fx - (int)fx, ty = fy - (int)fy;
                return Mathf.Lerp(Mathf.Lerp(grid[y0 * n + x0], grid[y0 * n + x1], tx),
                                  Mathf.Lerp(grid[y1 * n + x0], grid[y1 * n + x1], tx), ty);
            }

            var pixels = new Color32[size * size];
            for (int y = 0; y < size; y++)
                for (int x = 0; x < size; x++)
                {
                    float t = 0.45f * Sample(coarse, cells, x, y) + 0.35f * Sample(fine, cells * 4, x, y)
                              + 0.2f * (float)random.NextDouble();
                    Color c = Color.Lerp(dark, light, Mathf.Clamp01((t - 0.5f) * 1.6f + 0.5f));
                    c.a = 1f;
                    pixels[y * size + x] = c;
                }
            var texture = new Texture2D(size, size, TextureFormat.RGB24, true) { name = name + "Texture", wrapMode = TextureWrapMode.Repeat, anisoLevel = 4 };
            texture.SetPixels32(pixels);
            texture.Apply(true);
            AssetDatabase.CreateAsset(texture, $"{OutputDir}/{name}Texture.asset");
            return texture;
        }
    }
}

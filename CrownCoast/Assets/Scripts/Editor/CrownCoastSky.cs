using System.Collections.Generic;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace Redline.EditorTools
{
    public static partial class CrownCoastGenerator
    {
        const string WaterShaderPath = "Assets/Materials/World/Water.shader";
        const float ShadowDistance = 150f;

        /// <summary>A flat grid at sea level. Vertex red stores the water depth, for the turquoise shallows.</summary>
        static void BuildSea(Transform parent, Terrain terrain)
        {
            var axis = new List<float> { -4000f, -2000f, -800f };
            for (float v = -100f; v <= layout.size + 100f; v += 20f) axis.Add(v);
            axis.AddRange(new[] { layout.size + 800f, layout.size + 2000f, layout.size + 4000f });

            int n = axis.Count;
            var vertices = new Vector3[n * n];
            var colours = new Color[n * n];
            var triangles = new List<int>();
            for (int z = 0; z < n; z++)
                for (int x = 0; x < n; x++)
                {
                    var p = new Vector3(axis[x], layout.seaLevel, axis[z]);
                    bool inside = p.x >= 0f && p.x <= layout.size && p.z >= 0f && p.z <= layout.size;
                    float depth = inside ? -(terrain.SampleHeight(p) + terrain.transform.position.y) : 12f;
                    vertices[z * n + x] = p;
                    colours[z * n + x] = new Color(Mathf.Clamp01(depth / 11f), 0f, 0f, 1f);
                }
            for (int z = 0; z < n - 1; z++)
                for (int x = 0; x < n - 1; x++)
                {
                    int i = z * n + x;
                    triangles.AddRange(new[] { i, i + n, i + n + 1, i, i + n + 1, i + 1 });
                }
            var mesh = new Mesh { name = "Sea", indexFormat = IndexFormat.UInt32 };
            mesh.SetVertices(vertices);
            mesh.SetColors(colours);
            mesh.SetTriangles(triangles, 0);
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();
            AssetDatabase.CreateAsset(mesh, OutputDir + "/Sea.asset");

            var material = new Material(AssetDatabase.LoadAssetAtPath<Shader>(WaterShaderPath));
            AssetDatabase.CreateAsset(material, OutputDir + "/Water.mat");

            var go = new GameObject("Water", typeof(MeshFilter), typeof(MeshRenderer));
            go.transform.SetParent(parent, false);
            go.GetComponent<MeshFilter>().sharedMesh = mesh;
            var renderer = go.GetComponent<MeshRenderer>();
            renderer.sharedMaterial = material;
            renderer.shadowCastingMode = ShadowCastingMode.Off;
        }

        /// <summary>Warm afternoon sun, procedural sky, light fog in the sky colour, gradient ambient (no bake).</summary>
        static void BuildSky(Transform parent)
        {
            var go = new GameObject("Sun", typeof(Light));
            go.transform.SetParent(parent, false);
            go.transform.rotation = Quaternion.Euler(34f, 52f, 0f);
            var sun = go.GetComponent<Light>();
            sun.type = LightType.Directional;
            sun.color = new Color(1f, 0.9f, 0.73f);
            sun.intensity = 1.35f;
            sun.shadows = LightShadows.Soft;

            var sky = new Material(Shader.Find("Skybox/Procedural"));
            sky.SetFloat("_SunSize", 0.035f);
            sky.SetFloat("_AtmosphereThickness", 0.85f);
            sky.SetColor("_SkyTint", new Color(0.5f, 0.53f, 0.58f));
            sky.SetColor("_GroundColor", new Color(0.55f, 0.57f, 0.58f));
            sky.SetFloat("_Exposure", 1.15f);
            AssetDatabase.CreateAsset(sky, OutputDir + "/Sky.mat");

            RenderSettings.sun = sun;
            RenderSettings.skybox = sky;
            RenderSettings.ambientMode = AmbientMode.Trilight;
            RenderSettings.ambientSkyColor = new Color(0.66f, 0.77f, 0.94f);
            RenderSettings.ambientEquatorColor = new Color(0.70f, 0.66f, 0.60f);
            RenderSettings.ambientGroundColor = new Color(0.40f, 0.35f, 0.28f);
            RenderSettings.fog = true;
            RenderSettings.fogMode = FogMode.ExponentialSquared;
            RenderSettings.fogColor = new Color(0.70f, 0.78f, 0.85f);
            RenderSettings.fogDensity = 0.0003f;

            // Both live in the URP asset of the active quality level, not in ProjectSettings.
            var urp = GraphicsSettings.currentRenderPipeline as UniversalRenderPipelineAsset;
            if (urp != null && (!Mathf.Approximately(urp.shadowDistance, ShadowDistance) || urp.useSRPBatcher))
            {
                urp.shadowDistance = ShadowDistance;
                // With the SRP Batcher on, macOS players (URP 17.6, Metal) wrote NaN pixels on kit meshes, which
                // bloom spread into white balls with black centres. The Editor never shows it.
                urp.useSRPBatcher = false;
                EditorUtility.SetDirty(urp);
            }
        }
    }
}

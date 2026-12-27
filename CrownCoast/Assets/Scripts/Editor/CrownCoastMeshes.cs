using System.Collections.Generic;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

namespace Redline.EditorTools
{
    public static partial class CrownCoastGenerator
    {
        static Material asphaltMain, asphaltStreet, asphaltService, gravel, concrete, paintWhite, paintYellow, metal;

        static void CreateMaterials()
        {
            Texture2D grain = NoiseTexture("Asphalt", new Color(0.62f, 0.62f, 0.62f), Color.white, 48, 11);
            asphaltMain = Lit("AsphaltMain", new Color(0.15f, 0.155f, 0.165f), 0.16f, grain);
            asphaltStreet = Lit("AsphaltStreet", new Color(0.21f, 0.21f, 0.215f), 0.12f, grain);
            asphaltService = Lit("AsphaltService", new Color(0.26f, 0.245f, 0.225f), 0.08f, grain);
            gravel = Lit("Gravel", new Color(0.55f, 0.49f, 0.39f), 0.02f, grain);
            concrete = Lit("Concrete", new Color(0.66f, 0.64f, 0.59f), 0.1f, grain);
            paintWhite = Lit("PaintWhite", new Color(0.86f, 0.86f, 0.82f), 0.2f, null);
            paintYellow = Lit("PaintYellow", new Color(0.93f, 0.68f, 0.07f), 0.2f, null);
            metal = Lit("RailMetal", new Color(0.62f, 0.65f, 0.68f), 0.5f, null);
            metal.SetFloat("_Metallic", 0.7f);
        }

        static Material Lit(string name, Color color, float smoothness, Texture2D texture)
        {
            var material = new Material(Shader.Find("Universal Render Pipeline/Lit")) { enableInstancing = true };
            material.SetColor("_BaseColor", color);
            material.SetFloat("_Smoothness", smoothness);
            if (texture != null) material.SetTexture("_BaseMap", texture);
            AssetDatabase.CreateAsset(material, $"{OutputDir}/{name}.mat");
            return material;
        }

        /// <summary>Collects triangles for one mesh with up to a few materials.</summary>
        class MeshBuilder
        {
            public readonly List<Vector3> Vertices = new List<Vector3>();
            readonly List<Vector3> normals = new List<Vector3>();
            readonly List<Vector2> uvs = new List<Vector2>();
            readonly List<Material> materials = new List<Material>();
            readonly List<List<int>> triangles = new List<List<int>>();

            List<int> Submesh(Material material)
            {
                int i = materials.IndexOf(material);
                if (i < 0) { i = materials.Count; materials.Add(material); triangles.Add(new List<int>()); }
                return triangles[i];
            }

            public int Vertex(Vector3 p, Vector3 normal, Vector2 uv)
            {
                Vertices.Add(p); normals.Add(normal); uvs.Add(uv);
                return Vertices.Count - 1;
            }

            /// <summary>Two triangles for corners in order; (b - a) x (c - a) is the visible side.</summary>
            public void Quad(Material material, int a, int b, int c, int d)
            {
                List<int> t = Submesh(material);
                t.Add(a); t.Add(b); t.Add(c);
                t.Add(a); t.Add(c); t.Add(d);
            }

            /// <summary>A flat quad wound to face the given direction.</summary>
            public void Face(Material material, Vector3 a, Vector3 b, Vector3 c, Vector3 d, Vector3 facing)
            {
                Vector3 normal = Vector3.Cross(b - a, c - a) + Vector3.Cross(c - a, d - a);
                if (normal.sqrMagnitude < 1e-12f) return;
                if (Vector3.Dot(normal, facing) < 0f) { (b, d) = (d, b); normal = -normal; }
                normal.Normalize();
                Vector2 Uv(Vector3 p) => new Vector2(p.x + p.y, p.z + p.y) / 4f;
                Quad(material, Vertex(a, normal, Uv(a)), Vertex(b, normal, Uv(b)), Vertex(c, normal, Uv(c)), Vertex(d, normal, Uv(d)));
            }

            public Mesh ToMesh(string name)
            {
                var mesh = new Mesh { name = name };
                if (Vertices.Count > 65000) mesh.indexFormat = IndexFormat.UInt32;
                mesh.SetVertices(Vertices);
                mesh.SetNormals(normals);
                mesh.SetUVs(0, uvs);
                mesh.subMeshCount = triangles.Count;
                for (int i = 0; i < triangles.Count; i++) mesh.SetTriangles(triangles[i], i);
                mesh.RecalculateBounds();
                return mesh;
            }

            /// <summary>Creates the object; the mesh is stored inside the container asset.</summary>
            public GameObject Create(string name, Transform parent, Object container, bool render = true, bool collide = false, bool shadows = true)
            {
                Mesh mesh = ToMesh(name);
                AssetDatabase.AddObjectToAsset(mesh, container);
                var go = new GameObject(name);
                go.transform.SetParent(parent, false);
                if (render)
                {
                    go.AddComponent<MeshFilter>().sharedMesh = mesh;
                    var renderer = go.AddComponent<MeshRenderer>();
                    renderer.sharedMaterials = materials.ToArray();
                    if (!shadows) renderer.shadowCastingMode = ShadowCastingMode.Off;
                }
                if (collide) go.AddComponent<MeshCollider>().sharedMesh = mesh;
                return go;
            }
        }

        /// <summary>One asset file that holds a group of meshes.</summary>
        static Object Container(string name)
        {
            var mesh = new Mesh { name = name };
            AssetDatabase.CreateAsset(mesh, $"{OutputDir}/{name}.asset");
            return mesh;
        }
    }
}

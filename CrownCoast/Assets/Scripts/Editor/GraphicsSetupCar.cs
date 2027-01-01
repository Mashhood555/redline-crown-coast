using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

namespace Redline.EditorTools
{
    /// <summary>Car materials and the dark panels behind the rear grilles. Shared by every car.</summary>
    public static partial class GraphicsSetup
    {
        const string CarMaterials = "Assets/Materials/Vehicles/Aventador/";
        const string BackingName = "RearGrilleBacking";

        static Material CarMaterial(string name) => AssetDatabase.LoadAssetAtPath<Material>(CarMaterials + name + ".mat");

        static void Tune(string name, Color colour, float metallic, float smoothness)
        {
            var m = CarMaterial(name);
            m.SetColor("_BaseColor", colour);
            m.SetFloat("_Metallic", metallic);
            m.SetFloat("_Smoothness", smoothness);
            EditorUtility.SetDirty(m);
        }

        // A satin base under a mirror-smooth lacquer: depth in the colour, sharp sky reflections on top.
        static void ClearCoat(string name, Color colour)
        {
            var m = CarMaterial(name);
            m.shader = Shader.Find("Universal Render Pipeline/Complex Lit");
            m.SetColor("_BaseColor", colour);
            m.SetFloat("_Metallic", 0.55f);
            m.SetFloat("_Smoothness", 0.5f);
            m.SetFloat("_ClearCoat", 1f);
            m.SetFloat("_ClearCoatMask", 1f);
            m.SetFloat("_ClearCoatSmoothness", 0.9f);   // any sharper and the thin bevels sparkle
            m.EnableKeyword("_CLEARCOAT");
            EditorUtility.SetDirty(m);
        }

        [MenuItem("REDLINE/Graphics/Apply 6 - Cars")]
        public static void ApplyCars()
        {
            ClearCoat("RL_Car_Paint", new Color(0.56f, 0.035f, 0.03f));
            ClearCoat("RL_Car_Paint_Door", new Color(0.56f, 0.035f, 0.03f));
            ClearCoat("RL_Police_Door", CarMaterial("RL_Police_Door").GetColor("_BaseColor"));

            var glass = CarMaterial("RL_Glass");
            glass.shader = Shader.Find("REDLINE/Glass");
            glass.SetColor("_BaseColor", new Color(0.02f, 0.03f, 0.04f, 0.18f));
            glass.renderQueue = -1;
            EditorUtility.SetDirty(glass);
            Tune("RL_Gloss_Black", new Color(0.012f, 0.012f, 0.014f), 0f, 0.6f);
            var screen = CarMaterial("RL_Screen");
            screen.SetColor("_BaseColor", new Color(0.015f, 0.02f, 0.028f));
            screen.SetColor("_EmissionColor", new Color(0.02f, 0.07f, 0.13f));
            EditorUtility.SetDirty(screen);
            Tune("RL_Light_Lens", new Color(0.9f, 0.93f, 0.95f, 0.14f), 0f, 0.97f);
            Tune("RL_Light_Lens_Rear", new Color(0.6f, 0.02f, 0.02f, 0.45f), 0f, 0.97f);
            Tune("RL_Rim", new Color(0.66f, 0.67f, 0.7f), 1f, 0.72f);
            Tune("RL_Tyre", new Color(0.022f, 0.022f, 0.024f), 0f, 0.24f);
            Tune("RL_Brake_Disc", new Color(0.36f, 0.35f, 0.34f), 0.85f, 0.55f);
            Tune("RL_Grille", new Color(0.035f, 0.035f, 0.038f), 0.4f, 0.45f);
            Tune("RL_Matte_Black", new Color(0.03f, 0.03f, 0.032f), 0f, 0.3f);

            var front = CarMaterial("RL_Light_Front");
            front.SetColor("_EmissionColor", new Color(2.2f, 2.15f, 2.05f));
            var rear = CarMaterial("RL_Light_Rear");
            rear.SetColor("_EmissionColor", new Color(1.5f, 0.03f, 0.02f));
            EditorUtility.SetDirty(front);
            EditorUtility.SetDirty(rear);

            var mesh = BackingMesh();
            var black = LoadOrCreateMaterial(Root + "GrilleBacking.mat", "Universal Render Pipeline/Lit");
            black.SetColor("_BaseColor", new Color(0.006f, 0.006f, 0.006f));
            black.SetFloat("_Smoothness", 0.1f);
            black.SetFloat("_EnvironmentReflections", 0f);
            black.EnableKeyword("_ENVIRONMENTREFLECTIONS_OFF");
            foreach (var guid in AssetDatabase.FindAssets("t:Prefab", new[] { "Assets/Prefabs/Vehicles" }))
            {
                string path = AssetDatabase.GUIDToAssetPath(guid);
                var prefab = PrefabUtility.LoadPrefabContents(path);
                AddBacking(prefab.transform, mesh, black);
                PrefabUtility.SaveAsPrefabAsset(prefab, path);
                PrefabUtility.UnloadPrefabContents(prefab);
            }
            // Cars in the scene that are not instances of those prefabs.
            foreach (var car in InScene<Redline.Vehicle.VehicleController>().ToArray())
                if (!PrefabUtility.IsPartOfPrefabInstance(car)) AddBacking(car.transform, mesh, black);
            SaveAll();
            Debug.Log("GraphicsSetup: cars applied.");
        }

        static void AddBacking(Transform car, Mesh mesh, Material material)
        {
            if (mesh == null || car.GetComponentsInChildren<MeshRenderer>(true).All(r => !r.sharedMaterials.Contains(CarMaterial("RL_Grille"))))
                return;
            var go = Child(car, BackingName);
            Get<MeshFilter>(go).sharedMesh = mesh;
            var renderer = Get<MeshRenderer>(go);
            renderer.sharedMaterial = material;
            renderer.shadowCastingMode = ShadowCastingMode.Off;
        }

        // The outline of each rear grille, pushed just inside the body, filled with a flat dark sheet.
        static Mesh BackingMesh()
        {
            var car = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Prefabs/Vehicles/PlayerCar.prefab");
            var grille = CarMaterial("RL_Grille");
            var sides = new[] { new List<Vector3>(), new List<Vector3>() };
            foreach (var renderer in car.GetComponentsInChildren<MeshRenderer>(true))
            {
                var source = renderer.GetComponent<MeshFilter>().sharedMesh;
                var materials = renderer.sharedMaterials;
                var vertices = source.vertices;
                for (int i = 0; i < materials.Length && i < source.subMeshCount; i++)
                {
                    if (materials[i] != grille) continue;
                    foreach (int index in source.GetTriangles(i))
                    {
                        var p = car.transform.InverseTransformPoint(renderer.transform.TransformPoint(vertices[index]));
                        if (p.z < -1.8f && Mathf.Abs(p.x) > 0.36f && p.y > 0.45f) sides[p.x < 0f ? 0 : 1].Add(p);
                    }
                }
            }

            var points = new List<Vector3>();
            var triangles = new List<int>();
            foreach (var side in sides)
            {
                var hull = Hull(side);
                int first = points.Count;
                foreach (var p in hull) points.Add(p + new Vector3(0f, 0f, 0.035f));
                // Both windings, so the sheet shows whichever way the outline was walked.
                for (int i = 1; i + 1 < hull.Count; i++)
                    triangles.AddRange(new[] { first, first + i, first + i + 1, first, first + i + 1, first + i });
            }
            if (triangles.Count == 0) { Debug.LogError("GraphicsSetup: no rear grille found."); return null; }

            string path = Root + BackingName + ".asset";
            var mesh = AssetDatabase.LoadAssetAtPath<Mesh>(path);
            if (mesh == null)
            {
                mesh = new Mesh { name = BackingName };
                AssetDatabase.CreateAsset(mesh, path);
            }
            mesh.Clear();
            mesh.SetVertices(points);
            mesh.SetTriangles(triangles, 0);
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();
            EditorUtility.SetDirty(mesh);
            return mesh;
        }

        // Convex outline in the x-y plane (monotone chain), keeping each point's depth.
        static List<Vector3> Hull(List<Vector3> points)
        {
            var sorted = points.OrderBy(p => p.x).ThenBy(p => p.y).ToList();
            var hull = new List<Vector3>();
            if (sorted.Count < 3) return hull;
            float Turn(Vector3 o, Vector3 a, Vector3 b) => (a.x - o.x) * (b.y - o.y) - (a.y - o.y) * (b.x - o.x);
            void Walk(IEnumerable<Vector3> sequence)
            {
                int start = hull.Count;
                foreach (var p in sequence)
                {
                    while (hull.Count >= start + 2 && Turn(hull[hull.Count - 2], hull[hull.Count - 1], p) <= 0f)
                        hull.RemoveAt(hull.Count - 1);
                    hull.Add(p);
                }
                hull.RemoveAt(hull.Count - 1);
            }
            Walk(sorted);
            Walk(Enumerable.Reverse(sorted));
            return hull;
        }
    }
}

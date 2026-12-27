using System.Collections.Generic;
using Redline.World;
using UnityEngine;

namespace Redline.EditorTools
{
    public static partial class CrownCoastGenerator
    {
        // ------------------------------------------------------------------ bridge

        static void BuildBridge(Transform parent, Terrain terrain)
        {
            Object container = Container("Bridge");
            foreach (Path path in paths)
            {
                float hw = path.Road.HalfWidth, offset = hw + ShoulderWidth - 0.2f;
                var mesh = new MeshBuilder();
                var walls = new MeshBuilder();
                float nextPillar = -1f;
                for (int i = 0; i < path.Segments; i++)
                {
                    // Barriers reach a few metres past each end of the deck.
                    bool near = false;
                    for (int k = -3; k <= 3; k++) near |= path.Bridge[Mathf.Clamp(i + k, 0, path.Segments)];
                    if (!near) continue;

                    foreach (float side in new[] { -1f, 1f })
                    {
                        Wall(mesh, concrete, path, i, side * offset, 0.3f, -0.15f, 0.95f);
                        Wall(walls, concrete, path, i, side * offset, 0.3f, -0.15f, 0.95f);
                    }

                    if (!path.Bridge[i]) continue;
                    if (nextPillar < 0f) nextPillar = path.Distance[i] + 10f;
                    if (path.Distance[i] < nextPillar) continue;
                    nextPillar += 20f;
                    foreach (float side in new[] { -0.55f, 0.55f })
                    {
                        Vector3 top = path.At(i, side * hw, -DeckThickness + 0.05f);
                        float bed = terrain.SampleHeight(top) + terrain.transform.position.y - 0.5f;
                        if (bed < top.y - 1f) Pillar(mesh, walls, top, bed, 1.1f);
                    }
                }
                if (mesh.Vertices.Count == 0) continue;
                mesh.Create(path.Road.name + "_Barriers_Pillars", parent, container);
                walls.Create(path.Road.name + "_Collision", parent, container, render: false, collide: true);
            }
        }

        static void Pillar(MeshBuilder mesh, MeshBuilder collision, Vector3 top, float bottom, float radius)
        {
            const int sides = 10;
            for (int k = 0; k < sides; k++)
            {
                float a = k * Mathf.PI * 2f / sides, b = (k + 1) * Mathf.PI * 2f / sides;
                var da = new Vector3(Mathf.Cos(a), 0f, Mathf.Sin(a)) * radius;
                var db = new Vector3(Mathf.Cos(b), 0f, Mathf.Sin(b)) * radius;
                Vector3 foot = new Vector3(top.x, bottom, top.z);
                mesh.Face(concrete, foot + da, top + da, top + db, foot + db, da + db);
                collision.Face(concrete, foot + da, top + da, top + db, foot + db, da + db);
            }
        }

        /// <summary>A wall section between samples i and i + 1, from y0 to y1 above the road surface.</summary>
        static void Wall(MeshBuilder mesh, Material material, Path path, int i, float offset, float thickness, float y0, float y1)
        {
            float t = thickness * 0.5f;
            Vector3 a0 = path.At(i, offset - t, y0), a1 = path.At(i, offset - t, y1), b0 = path.At(i + 1, offset - t, y0), b1 = path.At(i + 1, offset - t, y1);
            Vector3 c0 = path.At(i, offset + t, y0), c1 = path.At(i, offset + t, y1), d0 = path.At(i + 1, offset + t, y0), d1 = path.At(i + 1, offset + t, y1);
            Vector3 right = path.Right[i], forward = new Vector3(-right.z, 0f, right.x);
            mesh.Face(material, a0, a1, b1, b0, -right);
            mesh.Face(material, c0, c1, d1, d0, right);
            mesh.Face(material, a1, b1, d1, c1, Vector3.up);
            mesh.Face(material, a0, a1, c1, c0, -forward);
            mesh.Face(material, b0, b1, d1, d0, forward);
        }

        // ------------------------------------------------------------------ guardrails and map walls

        static void BuildSafety(Transform parent, Terrain terrain)
        {
            Transform rails = Group("Guardrails", parent);
            Object container = Container("Guardrails");
            foreach (Path path in paths)
            {
                bool[] left = RailSamples(path, -1f, terrain), right = RailSamples(path, 1f, terrain);
                int piece = 0;
                for (int start = 0; start < path.Segments; start += SegmentsPerPiece)
                {
                    int end = Mathf.Min(start + SegmentsPerPiece, path.Segments);
                    var mesh = new MeshBuilder();
                    var walls = new MeshBuilder();
                    for (int i = start; i < end; i++)
                        foreach (float side in new[] { -1f, 1f })
                        {
                            bool[] rail = side < 0f ? left : right;
                            if (!rail[i] || !rail[i + 1]) continue;
                            float offset = side * (path.Road.HalfWidth + 1.2f);
                            Wall(mesh, metal, path, i, offset, 0.07f, 0.42f, 0.78f);
                            if (i % 2 == 0) Wall(mesh, metal, path, i, offset + side * 0.1f, 0.1f, -0.4f, 0.75f, 0.12f);
                            Wall(walls, metal, path, i, offset, 0.2f, -0.3f, 0.85f);
                        }
                    if (mesh.Vertices.Count == 0) continue;
                    mesh.Create($"{path.Road.name}_Rail_{piece:000}", rails, container);
                    walls.Create($"{path.Road.name}_RailCollision_{piece++:000}", rails, container, render: false, collide: true);
                }
            }

            // Invisible walls at the map edges. Out at sea the car is recovered long before it reaches them.
            Transform edges = Group("MapWalls", parent);
            float size = layout.size;
            MapWall(edges, "West", new Vector3(-1f, 140f, size * 0.5f), new Vector3(2f, 340f, size + 4f));
            MapWall(edges, "East", new Vector3(size + 1f, 140f, size * 0.5f), new Vector3(2f, 340f, size + 4f));
            MapWall(edges, "South", new Vector3(size * 0.5f, 140f, -1f), new Vector3(size + 4f, 340f, 2f));
            MapWall(edges, "North", new Vector3(size * 0.5f, 140f, size + 1f), new Vector3(size + 4f, 340f, 2f));
        }

        /// <summary>A short post: the same as a wall, but only along part of the segment.</summary>
        static void Wall(MeshBuilder mesh, Material material, Path path, int i, float offset, float thickness, float y0, float y1, float length)
        {
            Vector3 at = path.At(i, offset);
            Vector3 right = path.Right[i] * (thickness * 0.5f);
            Vector3 forward = new Vector3(-path.Right[i].z, 0f, path.Right[i].x) * (length * 0.5f);
            Vector3 bottom = Vector3.up * y0, top = Vector3.up * y1;
            Vector3[] c = { at - right - forward, at - right + forward, at + right + forward, at + right - forward };
            for (int k = 0; k < 4; k++)
            {
                Vector3 a = c[k], b = c[(k + 1) % 4];
                mesh.Face(material, a + bottom, a + top, b + top, b + bottom, (a + b) * 0.5f - at);
            }
        }

        /// <summary>
        /// Which samples need a rail on this side: the outside of mountain bends, and wherever the ground falls
        /// more than 4 m within 12 m of the road. Never across a junction; the bridge has its own barriers.
        /// </summary>
        static bool[] RailSamples(Path path, float side, Terrain terrain)
        {
            int count = path.P.Count;
            var wanted = new bool[count];
            float hw = path.Road.HalfWidth;
            int Wrap(int i) => path.Road.closed ? (i + count - 1) % (count - 1) : Mathf.Clamp(i, 0, count - 1);

            for (int i = 0; i < count; i++)
            {
                Vector3 p = path.P[i];
                if (layout.InZone("Mountain Pass", p) && p.y > 20f)
                {
                    Vector3 a = p - path.P[Wrap(i - 5)], b = path.P[Wrap(i + 5)] - p;
                    float turn = Vector2.SignedAngle(new Vector2(a.x, a.z), new Vector2(b.x, b.z)) * Mathf.Deg2Rad;
                    // Radius under 150 m. A positive (left) turn has its outside on the right.
                    if (Mathf.Abs(turn) > a.magnitude / 150f && Mathf.Sign(turn) == side)
                        for (int k = -5; k <= 5; k++) wanted[Wrap(i + k)] = true;
                }
                for (float from = 1f; from <= 12f && !wanted[i]; from += 1f)
                {
                    Vector3 q = p + path.Right[i] * (side * (hw + from));
                    if (p.y - (terrain.SampleHeight(q) + terrain.transform.position.y) > 4f) wanted[i] = true;
                }
            }

            for (int i = 0; i < count; i++)
            {
                if (!wanted[i]) continue;
                Vector3 q = path.At(i, side * (hw + 1.2f));
                bool blocked = path.Bridge[i] || layout.InJunction(q, 3f);
                for (int r = 0; r < layout.roads.Length && !blocked; r++)
                {
                    if (r == path.Index) continue;
                    layout.roads[r].Closest(q, out _, out float distance);
                    blocked = distance < layout.roads[r].HalfWidth + 3f;
                }
                if (blocked) wanted[i] = false;
            }
            return wanted;
        }

        static void MapWall(Transform parent, string name, Vector3 centre, Vector3 size)
        {
            Transform wall = Group(name, parent);
            wall.position = centre;
            wall.gameObject.AddComponent<BoxCollider>().size = size;
        }
    }
}

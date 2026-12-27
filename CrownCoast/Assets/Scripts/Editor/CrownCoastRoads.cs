using System.Collections.Generic;
using Redline.World;
using UnityEngine;

namespace Redline.EditorTools
{
    public static partial class CrownCoastGenerator
    {
        const float Step = 2f;                // mesh resolution along a road
        const int SegmentsPerPiece = 25;      // about 50 m
        const float ShoulderWidth = 1.5f, ShoulderFall = 0.10f;
        const float SkirtDepth = 1.5f, SkirtOut = 0.5f;
        const float DeckThickness = 1f;
        const float PaintLift = 0.015f;
        const float LineWidth = 0.15f;

        /// <summary>A road resampled at about 2 m, with distance along it and a horizontal "right" at every sample.</summary>
        class Path
        {
            public int Index;
            public WorldLayout.Road Road;
            public readonly List<Vector3> P = new List<Vector3>();
            public readonly List<Vector3> Right = new List<Vector3>();
            public readonly List<float> Distance = new List<float>();
            public readonly List<bool> Bridge = new List<bool>();
            public int Segments => P.Count - 1;
            public float Length => Distance[Distance.Count - 1];

            public Path(int index)
            {
                Index = index;
                Road = layout.roads[index];
                int n = Road.P.Length;
                for (int s = 0; s < Road.Segments; s++)
                {
                    Vector3 a = Road.P[s], b = Road.P[(s + 1) % n];
                    int parts = Mathf.Max(1, Mathf.RoundToInt(Vector3.Distance(a, b) / Step));
                    // Heights follow a smooth curve through the data points, so grade changes have no crease.
                    float before = Road.closed || s > 0 ? Road.P[(s - 1 + n) % n].y : 2f * a.y - b.y;
                    float after = Road.closed || s + 2 < n ? Road.P[(s + 2) % n].y : 2f * b.y - a.y;
                    for (int k = 0; k < parts; k++)
                    {
                        float t = k / (float)parts;
                        Vector3 point = Vector3.Lerp(a, b, t);
                        point.y = 0.5f * (2f * a.y + (b.y - before) * t + (2f * before - 5f * a.y + 4f * b.y - after) * t * t
                                          + (3f * a.y - before - 3f * b.y + after) * t * t * t);
                        P.Add(point);
                        Bridge.Add(Road.bridge[s] && (k == 0 || Road.bridge[(s + 1) % n]));
                    }
                }
                // A closed road repeats its first sample at the end, so the last piece meets the first exactly.
                P.Add(Road.closed ? Road.P[0] : Road.P[n - 1]);
                Bridge.Add(Road.closed ? Road.bridge[0] : Road.bridge[n - 1]);

                int count = P.Count;
                float travelled = 0f;
                for (int i = 0; i < count; i++)
                {
                    if (i > 0) travelled += Vector3.Distance(P[i - 1], P[i]);
                    Distance.Add(travelled);
                    Vector3 prev = i > 0 ? P[i - 1] : Road.closed ? P[count - 2] : P[0];
                    Vector3 next = i < count - 1 ? P[i + 1] : Road.closed ? P[1] : P[count - 1];
                    Vector3 f = Vector3.ProjectOnPlane(next - prev, Vector3.up).normalized;
                    Right.Add(new Vector3(f.z, 0f, -f.x));
                }
            }

            /// <summary>Point on the road surface at sample i, offset metres to the right, raised by dy.</summary>
            public Vector3 At(int i, float offset, float dy = 0f)
            {
                Vector3 q = P[i] + Right[i] * offset;
                q.y = layout.SurfaceHeight(Index, q, P[i].y) + dy;
                return q;
            }

            /// <summary>Same, at a distance along the road.</summary>
            public Vector3 AtDistance(float d, float offset, float dy = 0f)
            {
                int i = Distance.BinarySearch(d);
                if (i < 0) i = ~i - 1;
                i = Mathf.Clamp(i, 0, P.Count - 2);
                float t = Mathf.InverseLerp(Distance[i], Distance[i + 1], d);
                Vector3 q = Vector3.Lerp(P[i], P[i + 1], t) + Vector3.Lerp(Right[i], Right[i + 1], t).normalized * offset;
                q.y = layout.SurfaceHeight(Index, q, Mathf.Lerp(P[i].y, P[i + 1].y, t)) + dy;
                return q;
            }
        }

        static readonly List<Path> paths = new List<Path>();

        static void BuildRoads(Transform roads, Transform markings)
        {
            paths.Clear();
            for (int r = 0; r < layout.roads.Length; r++) paths.Add(new Path(r));

            foreach (Path path in paths)
            {
                WorldLayout.Road road = path.Road;
                string name = road.name.Replace(' ', '_');
                Object container = Container("Road_" + name);
                BuildSurface(path, Group(name, roads), container);
                BuildMarkings(path, Group(name, markings), container);
            }
        }

        // ------------------------------------------------------------------ asphalt, shoulders, skirt

        static void BuildSurface(Path path, Transform parent, Object container)
        {
            float hw = path.Road.HalfWidth, outer = hw + ShoulderWidth;
            Material asphalt = path.Road.kind == "main" ? asphaltMain : path.Road.kind == "street" ? asphaltStreet : asphaltService;
            int count = path.P.Count;

            // The cross-section, left to right. Each strip is a smooth surface with hard edges to its neighbours.
            var strips = new List<Vector3[,]>();
            Vector3[,] Strip(params System.Func<int, Vector3>[] columns)
            {
                var grid = new Vector3[columns.Length, count];
                for (int c = 0; c < columns.Length; c++)
                    for (int i = 0; i < count; i++) grid[c, i] = columns[c](i);
                strips.Add(grid);
                return grid;
            }
            Vector3 Skirt(int i, float side) => path.Bridge[i]
                ? path.At(i, side * outer, -DeckThickness)
                : path.At(i, side * (outer + SkirtOut), -ShoulderFall - SkirtDepth);
            // Shoulder and skirt heights follow the road edge, so they cannot catch on a tilted junction.
            Vector3 Outer(int i, float side)
            {
                Vector3 p = path.At(i, side * outer);
                p.y -= ShoulderFall;
                return p;
            }

            Strip(i => Skirt(i, -1f), i => Outer(i, -1f));
            Strip(i => Outer(i, -1f), i => path.At(i, -hw));
            Strip(i => path.At(i, -hw), i => path.At(i, -hw * 0.5f), i => path.At(i, 0f), i => path.At(i, hw * 0.5f), i => path.At(i, hw));
            Strip(i => path.At(i, hw), i => Outer(i, 1f));
            Strip(i => Outer(i, 1f), i => Skirt(i, 1f));

            // Texture repeats a whole number of times, so a closed loop has no seam.
            float tile = path.Length / Mathf.Max(1f, Mathf.Round(path.Length / 6f));

            Vector3 Normal(Vector3[,] g, int c, int i)
            {
                int i0 = i > 0 ? i - 1 : path.Road.closed ? count - 2 : 0;
                int i1 = i < count - 1 ? i + 1 : path.Road.closed ? 1 : count - 1;
                Vector3 along = g[c, i1] - g[c, i0];
                Vector3 across = g[Mathf.Min(c + 1, g.GetLength(0) - 1), i] - g[Mathf.Max(c - 1, 0), i];
                return Vector3.Cross(along, across).normalized;
            }

            int piece = 0;
            for (int start = 0; start < path.Segments; start += SegmentsPerPiece)
            {
                int end = Mathf.Min(start + SegmentsPerPiece, path.Segments);
                var mesh = new MeshBuilder();
                for (int s = 0; s < strips.Count; s++)
                {
                    Vector3[,] g = strips[s];
                    int columns = g.GetLength(0), first = mesh.Vertices.Count, rows = end - start + 1;
                    for (int c = 0; c < columns; c++)
                        for (int i = start; i <= end; i++)
                        {
                            float across = (Vector3.Dot(g[c, i] - path.P[i], path.Right[i])) / 6f;
                            mesh.Vertex(g[c, i], Normal(g, c, i), new Vector2(across, path.Distance[i] / tile));
                        }
                    for (int c = 0; c < columns - 1; c++)
                        for (int i = 0; i < rows - 1; i++)
                        {
                            bool deck = path.Bridge[start + i] && path.Bridge[start + i + 1];
                            Material material = s == 2 ? asphalt : deck ? concrete : gravel;
                            // A shoulder that runs across another road's mouth is paved, not a gravel stripe.
                            if ((s == 1 || s == 3) && OnOtherRoad(path.Index, (g[0, start + i] + g[1, start + i + 1]) * 0.5f))
                                material = asphalt;
                            int a = first + c * rows + i, d = first + (c + 1) * rows + i;
                            mesh.Quad(material, a, a + 1, d + 1, d);
                        }
                }
                // Underside of the bridge deck.
                for (int i = start; i < end; i++)
                    if (path.Bridge[i] && path.Bridge[i + 1])
                        mesh.Face(concrete, path.At(i, -outer, -DeckThickness), path.At(i + 1, -outer, -DeckThickness),
                                  path.At(i + 1, outer, -DeckThickness), path.At(i, outer, -DeckThickness), Vector3.down);

                if (!path.Road.closed)
                {
                    if (start == 0) EndCap(mesh, path, 0, -1f, outer);
                    if (end == path.Segments) EndCap(mesh, path, path.Segments, 1f, outer);
                }

                GameObject go = mesh.Create($"{path.Road.name}_{piece++:000}", parent, container, collide: true, shadows: false);
                go.AddComponent<DrivingSurface>().type = SurfaceType.Asphalt;
            }
        }

        static bool OnOtherRoad(int road, Vector3 q)
        {
            if (!layout.InJunction(q, 2f)) return false;
            for (int r = 0; r < layout.roads.Length; r++)
            {
                if (r == road) continue;
                layout.roads[r].Closest(q, out _, out float distance);
                if (distance < layout.roads[r].HalfWidth) return true;
            }
            return false;
        }

        /// <summary>A road that stops away from any junction gets a gravel lip and a skirt across its end.</summary>
        static void EndCap(MeshBuilder mesh, Path path, int i, float direction, float outer)
        {
            if (layout.InJunction(path.P[i])) return;
            Vector3 right = path.Right[i];
            Vector3 forward = new Vector3(-right.z, 0f, right.x) * direction;
            float hw = path.Road.HalfWidth;
            Vector3 a = path.At(i, -hw), b = path.At(i, hw);
            Vector3 c = path.At(i, outer, -ShoulderFall) + forward * ShoulderWidth;
            Vector3 d = path.At(i, -outer, -ShoulderFall) + forward * ShoulderWidth;
            mesh.Face(gravel, a, b, c, d, Vector3.up);
            Vector3 down = Vector3.down * SkirtDepth + forward * SkirtOut;
            mesh.Face(gravel, d, c, c + down, d + down, forward + Vector3.up * 0.3f);
        }

        // ------------------------------------------------------------------ markings

        static void BuildMarkings(Path path, Transform parent, Object container)
        {
            float hw = path.Road.HalfWidth;
            var mesh = new MeshBuilder();
            float pieceStart = 0f;
            int piece = 0;

            void Flush()
            {
                if (mesh.Vertices.Count > 0)
                    mesh.Create($"{path.Road.name}_lines_{piece++:000}", parent, container, shadows: false);
                mesh = new MeshBuilder();
            }
            void Line(float d0, float d1, float offset, Material material)
            {
                Vector3 mid = path.AtDistance((d0 + d1) * 0.5f, offset);
                if (layout.InJunction(mid, 0.5f)) return;
                mesh.Face(material, path.AtDistance(d0, offset - LineWidth * 0.5f, PaintLift), path.AtDistance(d1, offset - LineWidth * 0.5f, PaintLift),
                          path.AtDistance(d1, offset + LineWidth * 0.5f, PaintLift), path.AtDistance(d0, offset + LineWidth * 0.5f, PaintLift), Vector3.up);
            }

            float period = path.Length / Mathf.Max(1f, Mathf.Round(path.Length / 9f));
            int steps = Mathf.CeilToInt(path.Length);   // 1 m steps
            for (int k = 0; k < steps; k++)
            {
                float d0 = path.Length * k / steps, d1 = path.Length * (k + 1) / steps;
                Line(d0, d1, -(hw - 0.35f), paintWhite);
                Line(d0, d1, hw - 0.35f, paintWhite);

                if (path.Road.kind == "main" && layout.InZone("Mountain Pass", path.AtDistance(d0, 0f)))
                {
                    Line(d0, d1, -0.14f, paintYellow);
                    Line(d0, d1, 0.14f, paintYellow);
                }
                else if (Mathf.Repeat((d0 + d1) * 0.5f, period) < 3f) Line(d0, d1, 0f, paintWhite);

                if (d1 - pieceStart >= 50f) { Flush(); pieceStart = d1; }
            }
            StopLines(path, mesh);
            Flush();
        }

        /// <summary>
        /// A stop line on each arm of the smaller road: the one that ends at the junction, or at a crossroads
        /// the one with the higher priority number. Traffic keeps right.
        /// </summary>
        static void StopLines(Path path, MeshBuilder mesh)
        {
            var done = new List<Vector3>();
            foreach (WorldLayout.Junction j in layout.junctions)
            {
                if (System.Array.IndexOf(j.roads, path.Index) < 0) continue;
                var centre = new Vector3(j.x, j.y, j.z);
                if (done.Exists(p => WorldLayout.Flat(p, centre) < 2f)) continue;

                bool meetsBigger = false;
                bool ends = EndsAt(path.Index, centre);
                foreach (WorldLayout.Junction other in layout.junctions)
                {
                    if (WorldLayout.Flat(new Vector3(other.x, 0f, other.z), centre) > 2f) continue;
                    foreach (int r in other.roads)
                    {
                        if (r == path.Index) continue;
                        bool otherEnds = EndsAt(r, centre);
                        meetsBigger |= !otherEnds && (ends || r < path.Index);
                    }
                }
                if (!meetsBigger) continue;
                done.Add(centre);

                // Distance along this road of the junction centre.
                int nearest = 0;
                for (int i = 1; i < path.P.Count; i++)
                    if (WorldLayout.Flat(path.P[i], centre) < WorldLayout.Flat(path.P[nearest], centre)) nearest = i;
                float at = path.Distance[nearest], hw = path.Road.HalfWidth;

                foreach (float travel in new[] { 1f, -1f })   // approaching forwards, then backwards
                {
                    float d = at - travel * (j.radius + 0.8f);
                    if (d < 4f || d > path.Length - 4f) continue;
                    float inner = travel * 0.15f, outer = travel * (hw - 0.45f);
                    mesh.Face(paintWhite, path.AtDistance(d - 0.2f, inner, PaintLift), path.AtDistance(d + 0.2f, inner, PaintLift),
                              path.AtDistance(d + 0.2f, outer, PaintLift), path.AtDistance(d - 0.2f, outer, PaintLift), Vector3.up);
                }
            }
        }

        static bool EndsAt(int road, Vector3 point)
        {
            WorldLayout.Road r = layout.roads[road];
            return !r.closed && (WorldLayout.Flat(r.P[0], point) < 4f || WorldLayout.Flat(r.P[r.P.Length - 1], point) < 4f);
        }
    }
}

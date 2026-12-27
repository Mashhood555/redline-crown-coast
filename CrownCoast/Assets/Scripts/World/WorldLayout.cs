using System;
using UnityEngine;

namespace Redline.World
{
    /// <summary>
    /// The Crown Coast road data (crown_coast_layout.json) and the one rule that changes it: where two roads
    /// meet, the road with the higher priority number sits 1.5 cm lower and follows the other road's surface.
    /// Used by the editor generator and the editor tests; not needed by a build.
    /// </summary>
    [Serializable]
    public class WorldLayout
    {
        public const string JsonPath = "Assets/World/Data/crown_coast_layout.json";
        public const float JunctionDrop = 0.015f;
        public const float JunctionBlend = 15f;

        [Serializable] public class Spawn { public float x, y, z, yaw; }
        [Serializable] public class Zone { public string name; public float xMin, xMax, zMin, zMax; }
        [Serializable] public class Junction { public float x, y, z, radius; public int[] roads; }

        [Serializable]
        public class Road
        {
            public string name, kind;
            public float width;
            public bool closed;
            public int priority;
            public float[] points;
            public bool[] bridge;

            [NonSerialized] public Vector3[] P;
            public float HalfWidth => width * 0.5f;
            public int Segments => closed ? P.Length : P.Length - 1;

            /// <summary>Closest point of the centreline, measured on the ground plane.</summary>
            public Vector3 Closest(Vector3 q, out int segment, out float distance)
            {
                Vector3 best = P[0];
                float bestSq = float.MaxValue;
                segment = 0;
                for (int i = 0; i < Segments; i++)
                {
                    Vector3 a = P[i], b = P[(i + 1) % P.Length];
                    float abx = b.x - a.x, abz = b.z - a.z;
                    float t = Mathf.Clamp01(((q.x - a.x) * abx + (q.z - a.z) * abz) / Mathf.Max(1e-6f, abx * abx + abz * abz));
                    float dx = a.x + abx * t - q.x, dz = a.z + abz * t - q.z;
                    float sq = dx * dx + dz * dz;
                    if (sq >= bestSq) continue;
                    bestSq = sq;
                    segment = i;
                    best = Vector3.Lerp(a, b, t);
                }
                distance = Mathf.Sqrt(bestSq);
                return best;
            }
        }

        public float size, seaLevel;
        public Spawn spawn;
        public Road[] roads;
        public Junction[] junctions;
        public Zone[] zones;

        /// <summary>What Parse had to smooth, for reports. Empty when the data has no height steps.</summary>
        [NonSerialized] public string Repairs = "";

        public static WorldLayout Parse(string json)
        {
            var layout = JsonUtility.FromJson<WorldLayout>(json);
            foreach (Road road in layout.roads)
            {
                road.P = new Vector3[road.points.Length / 3];
                for (int i = 0; i < road.P.Length; i++)
                    road.P[i] = new Vector3(road.points[i * 3], road.points[i * 3 + 1], road.points[i * 3 + 2]);
                layout.RemoveSteps(road);
            }
            return layout;
        }

        /// <summary>
        /// A sudden jump between two neighbouring points would be a kerb across the road. It is spread over 30 m
        /// on each side, in memory only; the data file is not changed.
        /// </summary>
        void RemoveSteps(Road road)
        {
            const float threshold = 0.15f, reach = 30f;
            Vector3[] p = road.P;
            for (int i = 1; i < p.Length - 2; i++)
            {
                // Height change over this segment beyond what the slopes on either side explain.
                float jump = p[i + 1].y - p[i].y - 0.5f * (p[i].y - p[i - 1].y + p[i + 2].y - p[i + 1].y);
                if (Mathf.Abs(jump) < threshold) continue;
                Vector3 middle = (p[i] + p[i + 1]) * 0.5f;
                float length = Flat(p[i], p[i + 1]);
                for (int k = 0; k < p.Length; k++)
                {
                    float along = (k <= i ? -1f : 1f) * ((Mathf.Abs(k - (i + 0.5f))) * length);
                    if (Mathf.Abs(along) >= reach) continue;
                    float blend = Mathf.SmoothStep(0f, 1f, (along + reach) / (2f * reach));
                    p[k].y += jump * (blend - (k > i ? 1f : 0f));
                }
                Repairs += $"{road.name}: {jump * 100f:F0} cm height step at x {middle.x:F0}, z {middle.z:F0} ramped over {2f * reach:F0} m. ";
            }
        }

        public static float Flat(Vector3 a, Vector3 b) => new Vector2(a.x - b.x, a.z - b.z).magnitude;

        /// <summary>The road that keeps its height at this junction: the lowest priority number meeting here.</summary>
        int MainRoadAt(Junction junction)
        {
            int main = int.MaxValue;
            foreach (Junction other in junctions)
                if (Mathf.Abs(other.x - junction.x) < 2f && Mathf.Abs(other.z - junction.z) < 2f)
                    foreach (int r in other.roads) main = Mathf.Min(main, r);
            return main;
        }

        /// <summary>Surface height of a road at a point on (or beside) it whose centreline height is baseY.</summary>
        public float SurfaceHeight(int road, Vector3 q, float baseY)
        {
            float weight = 0f;
            int main = -1;
            foreach (Junction j in junctions)
            {
                if (Array.IndexOf(j.roads, road) < 0) continue;
                float d = new Vector2(q.x - j.x, q.z - j.z).magnitude;
                if (d >= j.radius + JunctionBlend) continue;
                int other = MainRoadAt(j);
                if (other >= road) continue;
                float w = Mathf.SmoothStep(0f, 1f, (j.radius + JunctionBlend - d) / JunctionBlend);
                if (w > weight) { weight = w; main = other; }
            }
            if (main < 0) return baseY;
            Vector3 c = roads[main].Closest(q, out _, out _);
            return Mathf.Lerp(baseY, SurfaceHeight(main, q, c.y) - JunctionDrop, weight);
        }

        /// <summary>True if the point lies inside the blend zone of a junction where this road is the lower one.</summary>
        public bool InBlendZone(int road, Vector3 q)
        {
            foreach (Junction j in junctions)
                if (Array.IndexOf(j.roads, road) >= 0 && MainRoadAt(j) < road
                    && new Vector2(q.x - j.x, q.z - j.z).magnitude < j.radius + JunctionBlend) return true;
            return false;
        }

        public bool InJunction(Vector3 q, float margin = 0f)
        {
            foreach (Junction j in junctions)
                if (new Vector2(q.x - j.x, q.z - j.z).magnitude < j.radius + margin) return true;
            return false;
        }

        public bool InZone(string zone, Vector3 q)
        {
            foreach (Zone z in zones)
                if (z.name == zone) return q.x >= z.xMin && q.x <= z.xMax && q.z >= z.zMin && q.z <= z.zMax;
            return false;
        }
    }
}

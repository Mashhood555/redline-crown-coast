using System;
using UnityEngine;

namespace Redline.Events
{
    /// <summary>
    /// The road centrelines, baked from the layout file by REDLINE/Build Events so that a player build has them.
    /// "s" is the flat distance along the Crown Loop from its first point.
    /// </summary>
    public class RoadMap : ScriptableObject
    {
        [Serializable]
        public class Road
        {
            public string name;
            public float width;
            public bool closed;
            public Vector3[] points;
        }

        public Road[] roads;
        public int loop;
        public float worldSize;

        float[] distances;

        public Road Loop => roads[loop];

        float[] Distances
        {
            get
            {
                if (distances != null && distances.Length == Loop.points.Length + 1) return distances;
                Vector3[] p = Loop.points;
                distances = new float[p.Length + 1];
                for (int i = 1; i <= p.Length; i++)
                {
                    Vector3 step = p[i % p.Length] - p[i - 1];
                    distances[i] = distances[i - 1] + new Vector2(step.x, step.z).magnitude;
                }
                return distances;
            }
        }

        public float Length => Distances[Distances.Length - 1];

        public Vector3 At(float s)
        {
            float[] d = Distances;
            s = Mathf.Repeat(s, Length);
            int i = Array.BinarySearch(d, s);
            if (i < 0) i = ~i - 1;
            i = Mathf.Clamp(i, 0, d.Length - 2);
            Vector3[] p = Loop.points;
            return Vector3.Lerp(p[i], p[(i + 1) % p.Length], Mathf.InverseLerp(d[i], d[i + 1], s));
        }

        /// <summary>Direction of increasing s, on the ground plane.</summary>
        public Vector3 Direction(float s)
        {
            Vector3 v = At(s + 3f) - At(s - 3f);
            v.y = 0f;
            return v.normalized;
        }

        /// <summary>s of the loop point closest to q, searched within a window around a previous value.</summary>
        public float Nearest(Vector3 q, float around, float window)
        {
            float best = around, bestSq = float.MaxValue;
            for (float s = around - window; s <= around + window; s += 1f)
            {
                Vector3 p = At(s);
                float sq = (p.x - q.x) * (p.x - q.x) + (p.z - q.z) * (p.z - q.z);
                if (sq < bestSq) { bestSq = sq; best = s; }
            }
            return Mathf.Repeat(best, Length);
        }

        /// <summary>Flat distance from q to the nearest asphalt edge of any road. Zero or less means on a road.</summary>
        public float OffRoad(Vector3 q)
        {
            float best = float.MaxValue;
            foreach (Road road in roads)
            {
                Vector3[] p = road.points;
                int segments = road.closed ? p.Length : p.Length - 1;
                float bestSq = float.MaxValue;
                for (int i = 0; i < segments; i++)
                {
                    Vector3 a = p[i], b = p[i + 1 == p.Length ? 0 : i + 1];
                    float abx = b.x - a.x, abz = b.z - a.z;
                    float t = Mathf.Clamp01(((q.x - a.x) * abx + (q.z - a.z) * abz) / Mathf.Max(1e-6f, abx * abx + abz * abz));
                    float dx = a.x + abx * t - q.x, dz = a.z + abz * t - q.z;
                    bestSq = Mathf.Min(bestSq, dx * dx + dz * dz);
                }
                best = Mathf.Min(best, Mathf.Sqrt(bestSq) - road.width * 0.5f);
            }
            return best;
        }
    }
}

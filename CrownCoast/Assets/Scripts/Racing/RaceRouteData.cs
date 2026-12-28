using UnityEngine;

namespace Redline.Racing
{
    /// <summary>
    /// One race route, baked by REDLINE/Build Races. The centreline is sampled at an even spacing, so "s" (metres
    /// along the route) maps straight to an index. Closed routes start at the start line; open routes begin a short
    /// way before it and run on past the finish.
    /// </summary>
    [CreateAssetMenu(menuName = "REDLINE/Race Route")]
    public class RaceRouteData : ScriptableObject
    {
        public string id, title;
        public bool closed;
        public int laps = 1;
        public bool allowsElimination;
        public float spacing = 4f;
        [Tooltip("Road centre at every spacing metres.")] public Vector3[] centre;
        public float[] halfWidth;
        [Tooltip("Racing line: metres to the right of the centre at each point.")] public float[] line;
        [Tooltip("s of the start line.")] public float startS;
        [Tooltip("Metres from the start line to the finish of one lap (closed) or of the whole route.")] public float lapLength;
        [Tooltip("Metres from the start line, in order; the last one is the lap line or finish.")] public float[] checkpoints;

        public float Length => closed ? centre.Length * spacing : (centre.Length - 1) * spacing;
        public float TotalDistance => closed ? lapLength * laps : lapLength;

        public float Wrap(float s) => closed ? Mathf.Repeat(s, Length) : Mathf.Clamp(s, 0f, Length - 0.01f);

        /// <summary>Shortest signed distance from a to b along the route.</summary>
        public float Delta(float a, float b)
        {
            float d = b - a;
            return closed ? Mathf.Repeat(d + Length * 0.5f, Length) - Length * 0.5f : d;
        }

        public int Index(int i)
        {
            int n = centre.Length;
            return closed ? ((i % n) + n) % n : Mathf.Clamp(i, 0, n - 1);
        }

        public Vector3 At(float s)
        {
            float f = Wrap(s) / spacing;
            int i = (int)f;
            return Vector3.Lerp(centre[Index(i)], centre[Index(i + 1)], f - i);
        }

        /// <summary>Flat direction of travel.</summary>
        public Vector3 Direction(float s)
        {
            Vector3 v = At(s + 3f) - At(s - 3f);
            v.y = 0f;
            return v.sqrMagnitude > 1e-4f ? v.normalized : Vector3.forward;
        }

        public Vector3 Right(float s)
        {
            Vector3 f = Direction(s);
            return new Vector3(f.z, 0f, -f.x);
        }

        float Sample(float[] values, float s)
        {
            float f = Wrap(s) / spacing;
            int i = (int)f;
            return Mathf.Lerp(values[Index(i)], values[Index(i + 1)], f - i);
        }

        public float HalfWidthAt(float s) => Sample(halfWidth, s);
        public float LineAt(float s) => Sample(line, s);
        public Vector3 Point(float s, float lateral) => At(s) + Right(s) * lateral;

        /// <summary>s of the closest centre point within a window round a previous value, and the offset to its right.</summary>
        public float Nearest(Vector3 q, float around, float window, out float lateral)
        {
            int from = Mathf.FloorToInt((around - window) / spacing), to = Mathf.CeilToInt((around + window) / spacing);
            float best = around, bestSq = float.MaxValue;
            for (int i = from; i < to; i++)
            {
                if (!closed && (i < 0 || i >= centre.Length - 1)) continue;
                Vector3 a = centre[Index(i)], b = centre[Index(i + 1)];
                float abx = b.x - a.x, abz = b.z - a.z;
                float t = Mathf.Clamp01(((q.x - a.x) * abx + (q.z - a.z) * abz) / Mathf.Max(1e-6f, abx * abx + abz * abz));
                float dx = q.x - a.x - abx * t, dz = q.z - a.z - abz * t;
                float sq = dx * dx + dz * dz;
                if (sq >= bestSq) continue;
                bestSq = sq;
                best = (i + t) * spacing;
            }
            best = Wrap(best);
            Vector3 right = Right(best), off = q - At(best);
            lateral = off.x * right.x + off.z * right.z;
            // Beyond the sideways offset: how far the point really is (it may be past a window edge).
            float distance = Mathf.Sqrt(bestSq);
            if (distance > Mathf.Abs(lateral) + 1f) lateral = Mathf.Sign(lateral == 0f ? 1f : lateral) * distance;
            return best;
        }

        /// <summary>s anywhere on the route that is closest to q.</summary>
        public float NearestAnywhere(Vector3 q, out float lateral) => Nearest(q, Length * 0.5f, Length * 0.5f, out lateral);
    }
}

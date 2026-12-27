using UnityEngine;

namespace Redline.Events
{
    /// <summary>A line across the road. Its transform faces the direction of increasing s.</summary>
    public class EventGate : MonoBehaviour
    {
        public float halfWidth = 8f;

        /// <summary>
        /// True if the move from a to b went through the gate. direction is +1 with increasing s, -1 against it;
        /// t is how far along the move the line was.
        /// </summary>
        public bool Crossed(Vector3 a, Vector3 b, out int direction, out float t)
        {
            Vector3 la = transform.InverseTransformPoint(a), lb = transform.InverseTransformPoint(b);
            direction = 0;
            t = 0f;
            if ((la.z < 0f) == (lb.z < 0f)) return false;
            t = la.z / (la.z - lb.z);
            Vector3 at = Vector3.Lerp(la, lb, t);
            if (Mathf.Abs(at.x) > halfWidth || Mathf.Abs(at.y) > 8f) return false;
            direction = lb.z >= 0f ? 1 : -1;
            return true;
        }

        public float Along(Vector3 q) => transform.InverseTransformPoint(q).z;
    }
}

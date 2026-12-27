using UnityEngine;

namespace Redline.Events
{
    /// <summary>A stretch of road between two gates, driven either way.</summary>
    public class DriftZone : MonoBehaviour
    {
        public DriftZoneData data;
        public EventGate startGate, endGate;

        /// <summary>+1 if this move entered at the start, -1 if it entered at the end, else 0.</summary>
        public int Entered(Vector3 from, Vector3 to)
        {
            if (startGate.Crossed(from, to, out int a, out _) && a > 0) return 1;
            if (endGate.Crossed(from, to, out int b, out _) && b < 0) return -1;
            return 0;
        }

        /// <summary>True when the move left the zone through either gate.</summary>
        public bool Left(Vector3 from, Vector3 to) =>
            (startGate.Crossed(from, to, out int a, out _) && a < 0) || (endGate.Crossed(from, to, out int b, out _) && b > 0);

        public int Stars(float points)
        {
            int n = 0;
            foreach (float needed in data.stars)
                if (needed > 0f && points >= needed) n++;
            return n;
        }
    }
}

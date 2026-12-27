using Redline.Vehicle;
using UnityEngine;

namespace Redline.World
{
    /// <summary>If the car drops below the sea, puts it back on the nearest road point, facing along the road, at rest.</summary>
    public class FallRecovery : MonoBehaviour
    {
        [SerializeField] VehicleController vehicle;
        [Tooltip("Road surface points and the road direction at each, filled by the world generator.")]
        [SerializeField] Vector3[] points;
        [SerializeField] Vector3[] directions;
        [SerializeField] float fallHeight = -3f;
        [SerializeField] float dropHeight = 0.05f;

        public int Recoveries { get; private set; }

        void FixedUpdate()
        {
            if (vehicle.Body.position.y < fallHeight) Recover();
        }

        void Recover()
        {
            Vector3 p = vehicle.Body.position;
            int best = 0;
            float bestSq = float.MaxValue;
            for (int i = 0; i < points.Length; i++)
            {
                float dx = points[i].x - p.x, dz = points[i].z - p.z;
                float sq = dx * dx + dz * dz;
                if (sq < bestSq) { bestSq = sq; best = i; }
            }
            // Face whichever way along the road is closer to where the car was heading.
            Vector3 forward = directions[best];
            if (Vector3.Dot(forward, vehicle.transform.forward) < 0f) forward = -forward;
            vehicle.Teleport(points[best] + Vector3.up * dropHeight, Quaternion.LookRotation(forward, Vector3.up));
            Recoveries++;
        }
    }
}

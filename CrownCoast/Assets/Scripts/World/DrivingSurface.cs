using UnityEngine;

namespace Redline.World
{
    public enum SurfaceType { Asphalt, Grass }

    /// <summary>
    /// Put this on a collider to say what the tyres are driving on. Colliders without it count as asphalt.
    /// Where a road collider lies on grass, keep the road a few millimetres higher so the wheels hit it first.
    /// </summary>
    public class DrivingSurface : MonoBehaviour
    {
        public SurfaceType type = SurfaceType.Asphalt;
    }
}

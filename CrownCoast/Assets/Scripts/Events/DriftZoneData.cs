using UnityEngine;

namespace Redline.Events
{
    /// <summary>A drift zone on the Crown Loop. Best value: banked points, higher is better.</summary>
    [CreateAssetMenu(menuName = "REDLINE/Drift Zone")]
    public class DriftZoneData : ScriptableObject
    {
        public string id, title;
        [Tooltip("Metres along the Crown Loop.")] public float sStart, sEnd;
        [Tooltip("Points for 1, 2 and 3 stars.")] public float[] stars = new float[3];
    }
}

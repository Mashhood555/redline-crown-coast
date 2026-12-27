using UnityEngine;

namespace Redline.Events
{
    /// <summary>A speed trap on the Crown Loop. Best value: km/h at the line, higher is better.</summary>
    [CreateAssetMenu(menuName = "REDLINE/Speed Trap")]
    public class SpeedTrapData : ScriptableObject
    {
        public string id, title;
        [Tooltip("Metres along the Crown Loop.")] public float s;
        [Tooltip("km/h for 1, 2 and 3 stars.")] public float[] stars = new float[3];
    }
}

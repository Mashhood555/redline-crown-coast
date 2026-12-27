using UnityEngine;

namespace Redline.Events
{
    /// <summary>A point-to-point race in increasing s. Best value: seconds, lower is better.</summary>
    [CreateAssetMenu(menuName = "REDLINE/Sprint")]
    public class SprintData : ScriptableObject
    {
        public string id, title;
        [Tooltip("Metres along the Crown Loop. The route may run past the loop's start.")] public float sStart, sEnd;
        [Tooltip("Seconds. 0 means no medal times have been measured yet.")] public float bronze, silver, gold;

        /// <summary>3 gold, 2 silver, 1 bronze, 0 none.</summary>
        public int Medal(float time) =>
            gold > 0f && time <= gold ? 3 : silver > 0f && time <= silver ? 2 : bronze > 0f && time <= bronze ? 1 : 0;
    }
}

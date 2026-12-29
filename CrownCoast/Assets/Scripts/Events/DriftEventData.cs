using Redline.Racing;
using UnityEngine;

namespace Redline.Events
{
    /// <summary>One route of the drift events: where, how long, who has learned to drive it, and the star scores.</summary>
    [CreateAssetMenu(menuName = "REDLINE/Drift Event")]
    public class DriftEventData : ScriptableObject
    {
        public string id, title;
        public RaceRouteData route;
        public DriftDriverData drivers;
        [Tooltip("Index in the race routes whose barriers are shown, or -1.")] public int barriers = -1;
        [Tooltip("Seconds; a car's run ends here even short of the finish.")] public float timeLimit = 200f;
        [Tooltip("Tandem Drift points for one, two and three stars, from the trained rivals' runs.")]
        public float[] stars = { 1000f, 2000f, 3000f };

        public int Stars(float points)
        {
            int n = 0;
            foreach (float needed in stars)
                if (needed > 0f && points >= needed) n++;
            return n;
        }
    }
}

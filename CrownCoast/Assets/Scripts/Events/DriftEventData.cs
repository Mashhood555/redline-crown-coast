using Redline.Racing;
using UnityEngine;

namespace Redline.Events
{
    /// <summary>One route of the drift events: where, how long, and the scores for stars and for the battle.</summary>
    [CreateAssetMenu(menuName = "REDLINE/Drift Event")]
    public class DriftEventData : ScriptableObject
    {
        public string id, title;
        public RaceRouteData route;
        [Tooltip("Index in the race routes whose barriers are shown, or -1.")] public int barriers = -1;
        [Tooltip("Seconds; the run ends here even short of the finish.")] public float timeLimit = 200f;
        [Tooltip("Seconds a measured drift run takes; the rivals' scores build up over this long.")]
        public float referenceTime = 140f;
        [Tooltip("Points for one, two and three stars.")] public float[] stars = { 1000f, 2000f, 3000f };
        [Tooltip("Battle score of an average rival on Easy, Normal and Hard.")]
        public float[] targets = { 1500f, 2500f, 3500f };
        [Tooltip("Each rival's share of the target, in the order of the race drivers.")]
        public float[] rivalShare = { 1.08f, 1.0f, 0.94f, 0.82f, 1.15f };

        public int Stars(float points)
        {
            int n = 0;
            foreach (float needed in stars)
                if (needed > 0f && points >= needed) n++;
            return n;
        }

        public float Target(int rival, Difficulty difficulty) =>
            Mathf.Round(targets[(int)difficulty] * rivalShare[rival] / 10f) * 10f;
    }
}

using UnityEngine;

namespace Redline.Events
{
    /// <summary>One sprint's scene objects. The race itself is run by EventManager.</summary>
    public class Sprint : MonoBehaviour
    {
        public SprintData data;
        [Tooltip("Where the car is placed, facing the route.")] public Transform startPoint;
        [Tooltip("In order; the last one is the finish.")] public EventGate[] checkpoints;
        [Tooltip("Metres from the start to each checkpoint.")] public float[] checkpointDistances;
        [Tooltip("Shown only on the next checkpoint.")] public GameObject[] beacons;
        public float startRadius = 9f;

        public float Length => checkpointDistances[checkpointDistances.Length - 1];

        public void ShowBeacon(int index)
        {
            for (int i = 0; i < beacons.Length; i++) beacons[i].SetActive(i == index);
        }
    }
}

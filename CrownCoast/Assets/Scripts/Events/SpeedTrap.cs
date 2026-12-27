using UnityEngine;

namespace Redline.Events
{
    /// <summary>Reads the speed as the car goes through the line, in either direction, once per pass.</summary>
    [RequireComponent(typeof(EventGate))]
    public class SpeedTrap : MonoBehaviour
    {
        const float RearmDistance = 15f;

        public SpeedTrapData data;
        public EventGate gate;
        bool armed = true;

        /// <summary>Returns the speed in km/h at the line, or a negative number if nothing was recorded.</summary>
        public float Tick(Vector3 from, Vector3 to, float speedFrom, float speedTo)
        {
            if (!armed) armed = Mathf.Abs(gate.Along(to)) > RearmDistance;
            if (!armed || !gate.Crossed(from, to, out _, out float t)) return -1f;
            armed = false;
            return Mathf.Lerp(speedFrom, speedTo, t);
        }

        public int Stars(float kmh)
        {
            int n = 0;
            foreach (float needed in data.stars)
                if (needed > 0f && kmh >= needed) n++;
            return n;
        }
    }
}

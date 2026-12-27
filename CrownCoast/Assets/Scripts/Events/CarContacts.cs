using UnityEngine;

namespace Redline.Events
{
    /// <summary>Counts body hits against walls and objects. Added to the car at run time; wheels never report here.</summary>
    public class CarContacts : MonoBehaviour
    {
        public int Hits { get; private set; }

        void OnCollisionEnter(Collision collision)
        {
            if (collision.relativeVelocity.magnitude < 1.5f || collision.contactCount == 0) return;
            if (Mathf.Abs(collision.GetContact(0).normal.y) < 0.5f) Hits++;   // not a landing
        }
    }
}

using UnityEngine;

namespace Redline.Events
{
    /// <summary>Counts body hits against walls and objects. Added to the car at run time; wheels never report here.</summary>
    public class CarContacts : MonoBehaviour
    {
        const float HitSpeed = 1.5f;      // any knock
        const float HardSpeed = 4.5f;     // straight into something: a crash, not a brush

        public int Hits { get; private set; }
        /// <summary>Hits on things that are not cars: walls, barriers, scenery.</summary>
        public int WallHits { get; private set; }
        /// <summary>Crashes hard enough to end a drift combo in the drift events.</summary>
        public int HardHits { get; private set; }

        void OnCollisionEnter(Collision collision)
        {
            if (collision.relativeVelocity.magnitude < HitSpeed || collision.contactCount == 0) return;
            Vector3 normal = collision.GetContact(0).normal;
            if (Mathf.Abs(normal.y) >= 0.5f) return;   // a landing
            Hits++;
            if (collision.rigidbody == null) WallHits++;
            if (Mathf.Abs(Vector3.Dot(collision.relativeVelocity, normal)) > HardSpeed) HardHits++;
        }
    }
}

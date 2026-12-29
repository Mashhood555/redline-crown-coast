using UnityEngine;

namespace Redline.Vehicle
{
    /// <summary>
    /// Smoke off the rear tyres while the car slides. One particle system per car with a fixed maximum, so the
    /// particles are pooled and nothing is created while driving.
    /// </summary>
    public class TyreSmoke : MonoBehaviour
    {
        const float SlipAngle = 14f, MinSpeed = 7f, SlipStart = 0.3f;

        [SerializeField] VehicleController vehicle;
        [SerializeField] WheelCollider rearLeft, rearRight;
        [SerializeField] ParticleSystem smoke;
        [Tooltip("Puffs per second per wheel in a full slide.")]
        [SerializeField] float rate = 45f;

        float owedLeft, owedRight;

        public int Alive => smoke != null ? smoke.particleCount : 0;
        public int Capacity => smoke != null ? smoke.main.maxParticles : 0;

        void OnDisable()
        {
            if (smoke != null) smoke.Clear();
        }

        void FixedUpdate()
        {
            Wheel(rearLeft, ref owedLeft);
            Wheel(rearRight, ref owedRight);
        }

        void Wheel(WheelCollider wheel, ref float owed)
        {
            if (!wheel.enabled || !wheel.GetGroundHit(out WheelHit hit)) return;
            float angle = vehicle.Speed > MinSpeed ? Mathf.InverseLerp(SlipAngle, 35f, vehicle.DriftAngle) : 0f;
            float spin = Mathf.InverseLerp(SlipStart, 1f, Mathf.Max(Mathf.Abs(hit.sidewaysSlip), Mathf.Abs(hit.forwardSlip)));
            float amount = Mathf.Max(angle, Mathf.Abs(wheel.rpm) > 60f || vehicle.Speed > 3f ? spin : 0f);
            if (amount <= 0.05f) { owed = 0f; return; }

            owed += rate * amount * Time.fixedDeltaTime;
            while (owed >= 1f)
            {
                owed -= 1f;
                var puff = new ParticleSystem.EmitParams
                {
                    position = hit.point + Vector3.up * 0.25f + Random.insideUnitSphere * 0.2f,
                    velocity = vehicle.Body.linearVelocity * 0.12f + Vector3.up * Random.Range(0.4f, 1.1f)
                               + Random.insideUnitSphere * 0.6f,
                    rotation = Random.Range(0f, 360f),
                    applyShapeToPosition = false
                };
                smoke.Emit(puff, 1);
            }
        }
    }
}

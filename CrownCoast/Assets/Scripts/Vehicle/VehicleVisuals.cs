using UnityEngine;

namespace Redline.Vehicle
{
    /// <summary>
    /// Presentation only: moves and steers the Wheel_XX objects from the WheelColliders, rolls only the
    /// _Spin child (calipers stay put) and turns the steering wheel.
    /// </summary>
    public class VehicleVisuals : MonoBehaviour
    {
        [System.Serializable]
        public struct WheelVisual
        {
            public WheelCollider collider;
            [Tooltip("Wheel_XX: follows suspension height and steering.")]
            public Transform wheel;
            [Tooltip("Wheel_XX_Spin: the only part that rolls (local X).")]
            public Transform spin;
        }

        [SerializeField] WheelVisual[] wheels = new WheelVisual[4];   // FL, FR, RL, RR
        [SerializeField] Transform steeringWheel;
        [SerializeField] float steeringWheelRatio = 5f;
        [SerializeField] float steeringWheelLimit = 170f;

        [Header("Brake lights")]
        [SerializeField] VehicleController vehicle;
        [SerializeField] Renderer brakeLightRenderer;
        [Tooltip("The shared rear light material. Only used to find its slot and base colours; never edited.")]
        [SerializeField] Material brakeLightMaterial;

        static readonly int BaseColorId = Shader.PropertyToID("_BaseColor");
        static readonly int EmissionColorId = Shader.PropertyToID("_EmissionColor");

        MaterialPropertyBlock lightBlock;
        int lightSlot = -1;
        bool lightOn;

        Vector3[] restPosition;
        Quaternion[] restRotation;
        Quaternion[] spinRestRotation;
        float[] spinAngle;
        Quaternion steeringRest;

        void Awake()
        {
            int n = wheels.Length;
            restPosition = new Vector3[n];
            restRotation = new Quaternion[n];
            spinRestRotation = new Quaternion[n];
            spinAngle = new float[n];
            for (int i = 0; i < n; i++)
            {
                restPosition[i] = wheels[i].wheel.localPosition;
                restRotation[i] = wheels[i].wheel.localRotation;
                spinRestRotation[i] = wheels[i].spin.localRotation;
            }
            if (steeringWheel != null) steeringRest = steeringWheel.localRotation;

            if (vehicle != null && brakeLightRenderer != null && brakeLightMaterial != null)
                lightSlot = System.Array.IndexOf(brakeLightRenderer.sharedMaterials, brakeLightMaterial);
            if (lightSlot >= 0)
            {
                lightBlock = new MaterialPropertyBlock();
                SetBrakeLight(false);
            }
        }

        /// <summary>Per-renderer override of the rear light colours, so the shared material stays untouched.</summary>
        void SetBrakeLight(bool on)
        {
            lightOn = on;
            VehicleConfig config = vehicle.Config;
            Color baseColor = brakeLightMaterial.GetColor(BaseColorId);
            if (!on) baseColor *= config.tailLightColor;
            baseColor.a = 1f;
            lightBlock.SetColor(BaseColorId, baseColor);
            lightBlock.SetColor(EmissionColorId,
                brakeLightMaterial.GetColor(EmissionColorId) * (on ? config.brakeLightEmission : config.tailLightEmission));
            brakeLightRenderer.SetPropertyBlock(lightBlock, lightSlot);
        }

        void LateUpdate()
        {
            float dt = Time.deltaTime;
            if (lightSlot >= 0 && vehicle.BrakeLightOn != lightOn) SetBrakeLight(vehicle.BrakeLightOn);
            for (int i = 0; i < wheels.Length; i++)
            {
                WheelCollider col = wheels[i].collider;
                Transform wheel = wheels[i].wheel;
                col.GetWorldPose(out Vector3 worldPos, out _);

                // Height from the suspension (in the parent's space so body roll/pitch is respected);
                // X/Z stay at the modelled position.
                Vector3 lp = restPosition[i];
                lp.y = wheel.parent.InverseTransformPoint(worldPos).y;
                wheel.localPosition = lp;
                wheel.localRotation = Quaternion.Euler(0f, col.steerAngle, 0f) * restRotation[i];

                spinAngle[i] = Mathf.Repeat(spinAngle[i] + col.rpm * 6f * dt, 360f);
                wheels[i].spin.localRotation = spinRestRotation[i] * Quaternion.Euler(spinAngle[i], 0f, 0f);
            }

            if (steeringWheel != null)
            {
                // Local +Z points forward, so a positive turn about it is clockwise as seen by the driver.
                float steer = 0.5f * (wheels[0].collider.steerAngle + wheels[1].collider.steerAngle);
                float angle = Mathf.Clamp(steer * steeringWheelRatio, -steeringWheelLimit, steeringWheelLimit);
                steeringWheel.localRotation = steeringRest * Quaternion.Euler(0f, 0f, angle);
            }
        }
    }
}

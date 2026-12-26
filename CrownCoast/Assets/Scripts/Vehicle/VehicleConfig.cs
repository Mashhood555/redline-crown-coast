using UnityEngine;

namespace Redline.Vehicle
{
    /// <summary>One WheelCollider friction curve, stored in a Inspector-friendly form.</summary>
    [System.Serializable]
    public struct FrictionSettings
    {
        public float extremumSlip;
        public float extremumValue;
        public float asymptoteSlip;
        public float asymptoteValue;
        public float stiffness;

        public FrictionSettings(float exSlip, float exValue, float asSlip, float asValue, float stiff)
        {
            extremumSlip = exSlip; extremumValue = exValue;
            asymptoteSlip = asSlip; asymptoteValue = asValue; stiffness = stiff;
        }

        /// <summary>Builds the WheelCollider curve, with an optional stiffness multiplier (used for drift grip loss).</summary>
        public WheelFrictionCurve ToCurve(float stiffnessScale = 1f)
        {
            return new WheelFrictionCurve
            {
                extremumSlip = extremumSlip,
                extremumValue = extremumValue,
                asymptoteSlip = asymptoteSlip,
                asymptoteValue = asymptoteValue,
                stiffness = stiffness * stiffnessScale
            };
        }
    }

    /// <summary>
    /// All tuning values for one vehicle. Create more assets for other cars:
    /// Assets > Create > REDLINE > Vehicle Config. Defaults are the PlayerCar starting values.
    /// </summary>
    [CreateAssetMenu(menuName = "REDLINE/Vehicle Config", fileName = "VehicleConfig")]
    public class VehicleConfig : ScriptableObject
    {
        [Header("Rigidbody")]
        public float mass = 1600f;
        public Vector3 centerOfMass = new Vector3(0f, 0.40f, -0.15f);
        public float linearDamping = 0f;
        public float angularDamping = 0.05f;

        [Header("Wheels & suspension")]
        public float frontWheelRadius = 0.333f;
        public float rearWheelRadius = 0.354f;
        [Tooltip("Total suspension travel (m).")]
        public float suspensionDistance = 0.20f;
        [Tooltip("WheelCollider spring target position (0-1).")]
        public float targetPosition = 0.21f;
        public float frontSpring = 45000f;
        public float rearSpring = 55000f;
        public float frontDamper = 4000f;
        public float rearDamper = 4900f;
        public float frontWheelMass = 25f;
        public float rearWheelMass = 30f;
        public float forceAppPointDistance = 0.15f;
        [Tooltip("WheelCollider.ConfigureVehicleSubsteps: speed threshold (m/s), steps below, steps above.")]
        public float substepSpeedThreshold = 5f;
        public int substepsBelow = 12;
        public int substepsAbove = 15;

        [Header("Tyre friction")]
        public FrictionSettings forwardFriction = new FrictionSettings(0.35f, 1.0f, 0.80f, 0.75f, 1.6f);
        public FrictionSettings frontSidewaysFriction = new FrictionSettings(0.22f, 1.0f, 0.60f, 0.80f, 1.65f);
        public FrictionSettings rearSidewaysFriction = new FrictionSettings(0.25f, 1.0f, 0.70f, 0.85f, 1.80f);

        [Header("Engine")]
        [Tooltip("X = RPM, Y = engine torque (Nm).")]
        public AnimationCurve torqueCurve = DefaultTorqueCurve();
        public float idleRpm = 1000f;
        public float limiterRpm = 8500f;
        [Tooltip("RPM the clutch lets the engine hold at full throttle while the car is crawling away.")]
        public float launchRpm = 4500f;
        public float drivetrainEfficiency = 0.9f;
        [Tooltip("Engine braking torque (Nm) at the limiter with the throttle closed; scales with RPM.")]
        public float engineBrakeTorque = 50f;

        [Header("Gearbox")]
        public float[] forwardGears = { 3.91f, 2.44f, 1.81f, 1.46f, 1.19f, 0.97f, 0.84f };
        public float reverseRatio = 2.93f;
        public float finalDrive = 3.54f;
        public float shiftUpRpm = 8200f;
        public float shiftDownRpm = 4000f;
        public float shiftTime = 0.15f;
        [Tooltip("Minimum time in a gear after a shift (stops gear hunting).")]
        public float minTimeInGear = 0.4f;
        public float maxReverseSpeedKmh = 50f;

        [Header("Brakes")]
        public float frontBrakeTorque = 2800f;
        public float rearBrakeTorque = 1700f;
        public float handbrakeTorque = 5000f;
        [Tooltip("Brake torque holding the car still when parked (no input, nearly stopped).")]
        public float parkingBrakeTorque = 2500f;
        [Tooltip("Braking slip ratio above which ABS releases the brake.")]
        public float absSlipThreshold = 0.30f;

        [Header("Steering")]
        public float maxSteerAngle = 34f;
        public float minSteerAngle = 9f;
        public float steerFullSpeedKmh = 200f;
        [Tooltip("Keyboard steering build-up speed (input units/s) at rest and at full steering speed.")]
        public float steerRise = 5f;
        public float steerRiseHighSpeed = 2.2f;
        public float steerReturn = 7f;

        [Header("Aero")]
        public float airDensity = 1.2f;
        [Tooltip("Cd x frontal area (m2).")]
        public float dragArea = 0.70f;
        [Tooltip("Cl x reference area (m2).")]
        public float downforceArea = 1.0f;

        [Header("Anti-roll bars (N per unit of normalised travel difference)")]
        public float frontAntiRoll = 7000f;
        public float rearAntiRoll = 5500f;

        [Header("Driver assists")]
        [Range(0f, 1f)] public float tractionControlStrength = 0.7f;
        public float tractionControlSlip = 0.35f;
        [Range(0f, 1f)] public float stabilityStrength = 0.4f;
        [Tooltip("Yaw damping torque (Nm per rad/s of excess yaw rate) at strength 1.")]
        public float stabilityGain = 4000f;
        [Tooltip("Grip limit used to decide how much yaw rate is 'expected' from the steering (m/s2).")]
        public float stabilityLatAccel = 12f;

        [Header("Drifting")]
        [Tooltip("Rear sideways stiffness multiplier while the handbrake is held.")]
        [Range(0.2f, 1f)] public float handbrakeRearGrip = 0.55f;
        public float gripRestoreTime = 0.5f;
        public float driftAngleThreshold = 12f;
        [Tooltip("Traction control and stability strength are multiplied by this while drifting.")]
        [Range(0f, 1f)] public float driftAssistRelax = 0.2f;
        public float countersteerGain = 0.4f;
        public float countersteerMax = 12f;

        static AnimationCurve DefaultTorqueCurve()
        {
            var c = new AnimationCurve(
                new Keyframe(1000f, 400f), new Keyframe(2000f, 500f), new Keyframe(3500f, 600f),
                new Keyframe(5500f, 690f), new Keyframe(7000f, 660f), new Keyframe(8250f, 596f),
                new Keyframe(8500f, 540f));
            for (int i = 0; i < c.length; i++) c.SmoothTangents(i, 0f);
            return c;
        }
    }
}

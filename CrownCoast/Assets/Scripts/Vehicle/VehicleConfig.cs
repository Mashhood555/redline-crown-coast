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
        [Tooltip("Upshift only once road-speed RPM has reached this fraction of shiftUpRpm, so a burnout never shifts.")]
        [Range(0.5f, 1f)] public float upshiftMinRoadFraction = 0.8f;
        public float shiftTime = 0.1f;
        [Tooltip("Minimum time in a gear after a shift (stops gear hunting).")]
        public float minTimeInGear = 0.4f;
        public float maxReverseSpeedKmh = 50f;

        [Header("Brakes")]
        public float frontBrakeTorque = 2500f;
        public float rearBrakeTorque = 1450f;
        public float handbrakeTorque = 5000f;
        [Tooltip("Brake torque holding the car still when parked (no input, nearly stopped).")]
        public float parkingBrakeTorque = 2500f;
        [Tooltip("Braking slip ratio ABS holds each wheel at (tyre grip peaks at forwardFriction.extremumSlip).")]
        public float absSlipThreshold = 0.30f;
        [Tooltip("How fast ABS releases and reapplies (trim units per second).")]
        public float absReleaseRate = 8f;
        public float absReapplyRate = 6f;
        [Tooltip("Limits of the ABS trim on the estimated tyre capacity (1 = load x radius x peak grip).")]
        public float absTrimMin = 0.4f;
        public float absTrimMax = 1.3f;
        [Tooltip("ABS brake limit on grass, on top of the grass grip (the grass drag already slows the car a lot).")]
        [Range(0.3f, 1f)] public float absGrassScale = 0.72f;
        [Tooltip("Brake torque rises from x1 at the start speed to this multiplier at the end speed.")]
        public float brakeBoostMax = 2.8f;
        public float brakeBoostStartKmh = 100f;
        public float brakeBoostEndKmh = 160f;

        [Header("High-speed braking (foot brake only)")]
        [Tooltip("Forward tyre grip multiplier while braking: x1 at the start speed, this at the end speed. Sideways grip is unchanged.")]
        public float brakeGripMax = 1.5f;
        public float brakeGripStartKmh = 100f;
        public float brakeGripEndKmh = 250f;
        [Tooltip("Air brake fades in between these speeds; its force then grows with speed squared.")]
        public float airBrakeStartKmh = 120f;
        public float airBrakeFullKmh = 160f;
        [Tooltip("Extra Cd x area and Cl x area (m2), applied at the centre of mass.")]
        public float airBrakeDragArea = 2.2f;
        public float airBrakeDownforceArea = 2.0f;
        [Tooltip("Time to blend the braking bonuses in and out (s).")]
        public float brakeBlendTime = 0.1f;
        [Tooltip("Extra yaw damping while braking (Nm per rad/s of yaw beyond what the steering asks for).")]
        public float brakeStabilityGain = 12000f;

        [Header("Brake lights (multipliers on the rear light material)")]
        public float tailLightEmission = 0.35f;
        public float tailLightColor = 0.5f;
        public float brakeLightEmission = 4f;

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

        [Header("Power handbrake (throttle + handbrake)")]
        [Tooltip("Fraction of handbrakeTorque applied to the rear while the throttle is held.")]
        [Range(0f, 1f)] public float powerHandbrakeBrake = 0.12f;
        [Tooltip("How fast rear grip blends down (scale units per second).")]
        public float gripDropRate = 8f;

        [Header("Donut")]
        public float donutMaxSpeedKmh = 25f;
        public float donutExitSpeedKmh = 40f;
        public float donutRearSideGrip = 0.14f;
        public float donutRearForwardGrip = 0.6f;
        [Tooltip("Light front 'brake' as a force resisting front-axle movement (N per m/s), so the car pivots on its nose. " +
                 "A WheelCollider brake torque is not used: at walking pace it pins the car while the rears freewheel.")]
        public float donutPivotDamping = 6000f;
        public float donutPivotMaxForce = 6000f;
        public float donutYawRate = 2.2f;
        public float donutYawGain = 13000f;
        public float donutYawMaxTorque = 17000f;

        [Header("Held drift")]
        public float driftEnterAngle = 15f;
        public float driftExitAngle = 10f;
        public float driftHoldRearGrip = 0.8f;
        [Tooltip("Slip angle the assist leans toward with neutral steering (deg).")]
        public float driftTargetAngle = 30f;
        [Tooltip("Extra target angle when steering fully into the turn (deg). Full countersteer targets 0.")]
        public float driftSteerRange = 12f;
        public float driftYawGain = 250f;
        [Tooltip("Damping on the rate of change of slip angle (Nm per deg/s).")]
        public float driftYawDamping = 60f;
        public float driftYawMaxTorque = 6000f;

        [Header("Spin recovery")]
        public float spinDampStartAngle = 45f;
        public float spinDampFullAngle = 80f;
        public float spinDampGain = 6000f;
        public float spinDampMaxTorque = 9000f;

        [Header("Tyre marks")]
        public float skidSideSlipStart = 0.25f;
        public float skidSideSlipFull = 0.6f;
        public float skidSpinSlipStart = 0.5f;
        public float skidSpinSlipFull = 1f;
        public float skidBrakeSlipStart = 0.2f;
        public float skidBrakeSlipFull = 0.5f;
        [Range(0f, 1f)] public float skidMaxOpacity = 0.75f;
        public float skidFrontWidth = 0.25f;
        public float skidRearWidth = 0.33f;
        [Tooltip("Height of the strip above the collision surface (road paint sits at 0.02).")]
        public float skidLift = 0.03f;
        public float skidSectionLength = 0.3f;

        [Header("Grass")]
        [Tooltip("Tyre stiffness multiplier on grass.")]
        [Range(0.2f, 1f)] public float grassGrip = 0.6f;
        [Tooltip("Extra resistance on grass (N) = rolling + drag * speed^2 (speed in m/s), capped at the maximum.")]
        public float grassRollingResistance = 1200f;
        public float grassDragPerSpeedSq = 6f;
        public float grassMaxResistance = 10000f;
        [Tooltip("Time for a wheel to change fully between asphalt and grass (s).")]
        public float surfaceBlendTime = 0.15f;
        public Color32 grassSkidColor = new Color32(95, 66, 38, 255);
        [Tooltip("Tyre mark opacity on grass, relative to asphalt.")]
        [Range(0f, 1f)] public float grassSkidOpacity = 0.55f;

        [Header("Sense of speed")]
        [Tooltip("X = km/h, Y = 0..1 blend between the minimum and maximum FOV.")]
        public AnimationCurve speedFovCurve = new AnimationCurve(
            new Keyframe(0f, 0f), new Keyframe(100f, 0.12f), new Keyframe(200f, 0.6f), new Keyframe(300f, 1f));
        public float chaseFovMin = 60f;
        public float chaseFovMax = 88f;
        public float cockpitFovMin = 65f;
        public float cockpitFovMax = 78f;
        [Tooltip("Chase camera drop at full speed (m).")]
        public float chaseSpeedDrop = 0.3f;
        [Tooltip("Chase distance change per m/s2 of acceleration (m).")]
        public float chaseAccelPull = 0.08f;
        public float chaseMaxPullBack = 0.7f;
        public float chaseMaxPushIn = 0.5f;
        public float shakeStartKmh = 150f;
        public float shakeFullKmh = 320f;
        public float chaseShake = 0.025f;
        public float cockpitShake = 0.004f;
        public float shakeFrequency = 18f;
        public float motionBlurStartKmh = 60f;
        public float motionBlurFullKmh = 280f;
        [Range(0f, 1f)] public float motionBlurIntensity = 0.3f;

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

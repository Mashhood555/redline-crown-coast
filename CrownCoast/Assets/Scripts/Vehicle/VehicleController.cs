using UnityEngine;

namespace Redline.Vehicle
{
    /// <summary>
    /// Rigidbody + WheelCollider vehicle physics (rear-wheel drive). All forces are applied in FixedUpdate.
    /// Tuning lives in the VehicleConfig asset; presentation lives in VehicleVisuals / VehicleCamera.
    /// </summary>
    [RequireComponent(typeof(Rigidbody))]
    public class VehicleController : MonoBehaviour
    {
        [SerializeField] VehicleConfig config;
        [SerializeField] VehicleInput input;
        [SerializeField] WheelCollider frontLeft;
        [SerializeField] WheelCollider frontRight;
        [SerializeField] WheelCollider rearLeft;
        [SerializeField] WheelCollider rearRight;

        // Wheel order used by the per-wheel arrays below.
        const int FL = 0, FR = 1, RL = 2, RR = 3;

        Rigidbody body;
        VehicleEngine engine;
        readonly WheelCollider[] wheels = new WheelCollider[4];
        readonly bool[] grounded = new bool[4];
        readonly float[] forwardSlip = new float[4];
        readonly float[] compression = new float[4];   // 0 = fully extended, 1 = fully compressed
        readonly Vector3[] wheelPos = new Vector3[4];
        readonly float[] absFactor = { 1f, 1f, 1f, 1f };

        float wheelBase = 2.7f;
        float steerInput;        // smoothed driver steering, -1..1
        float steerAngle;        // final front wheel angle (deg)
        float rearGrip = 1f;     // rear sideways stiffness multiplier (handbrake)
        float appliedRearGrip = -1f;
        float tcFactor = 1f;
        float driftBlend;
        bool reverseMode;
        bool resetRequested;
        float driveInput, brakeInput;

        // Telemetry for UI, camera and tests.
        public Rigidbody Body => body;
        public VehicleConfig Config => config;
        public float ForwardSpeed { get; private set; }
        public float Speed { get; private set; }
        public float SpeedKmh => Speed * 3.6f;
        /// <summary>Signed angle between heading and velocity (deg). Positive = velocity points to the right of the nose.</summary>
        public float SlipAngle { get; private set; }
        public float DriftAngle => Mathf.Abs(SlipAngle);
        public bool IsDrifting => driftBlend > 0.5f;
        public float Rpm => engine != null ? engine.Rpm : 0f;
        public int Gear => engine != null ? engine.Gear : 1;
        public float SteerAngle => steerAngle;
        public float TractionCutFactor => tcFactor;
        public float RearGripScale => rearGrip;

        void Awake()
        {
            EnsureInitialised();
            ApplyConfig();
            ConfigureSubsteps();
        }

        // Also runs after a script reload in Play Mode, when non-serialized runtime state is lost.
        void OnEnable() => EnsureInitialised();

        /// <summary>Builds the runtime-only state (wheel array, rigidbody, engine, wheelbase) if it is missing.</summary>
        void EnsureInitialised()
        {
            if (wheels[FL] == null) { wheels[FL] = frontLeft; wheels[FR] = frontRight; wheels[RL] = rearLeft; wheels[RR] = rearRight; }
            if (body == null) body = GetComponent<Rigidbody>();
            if (engine == null && config != null) engine = new VehicleEngine(config);
            if (frontLeft != null && rearLeft != null)
                wheelBase = Mathf.Abs(transform.InverseTransformPoint(frontLeft.transform.position).z
                                      - transform.InverseTransformPoint(rearLeft.transform.position).z);
        }

        /// <summary>Pushes the config onto the Rigidbody and WheelColliders. Also called by the editor rig setup.</summary>
        [ContextMenu("Apply Config")]
        public void ApplyConfig()
        {
            if (config == null) return;
            body = GetComponent<Rigidbody>();
            body.mass = config.mass;
            body.centerOfMass = config.centerOfMass;
            body.linearDamping = config.linearDamping;
            body.angularDamping = config.angularDamping;
            body.interpolation = RigidbodyInterpolation.Interpolate;
            body.collisionDetectionMode = CollisionDetectionMode.ContinuousDynamic;

            ConfigureWheel(frontLeft, true);
            ConfigureWheel(frontRight, true);
            ConfigureWheel(rearLeft, false);
            ConfigureWheel(rearRight, false);
        }

        void ConfigureWheel(WheelCollider w, bool front)
        {
            w.radius = front ? config.frontWheelRadius : config.rearWheelRadius;
            w.mass = front ? config.frontWheelMass : config.rearWheelMass;
            w.suspensionDistance = config.suspensionDistance;
            w.forceAppPointDistance = config.forceAppPointDistance;
            w.suspensionSpring = new JointSpring
            {
                spring = front ? config.frontSpring : config.rearSpring,
                damper = front ? config.frontDamper : config.rearDamper,
                targetPosition = config.targetPosition
            };
            w.forwardFriction = config.forwardFriction.ToCurve();
            w.sidewaysFriction = (front ? config.frontSidewaysFriction : config.rearSidewaysFriction).ToCurve();
        }

        void ConfigureSubsteps()
        {
            foreach (var w in wheels)
                w.ConfigureVehicleSubsteps(config.substepSpeedThreshold, config.substepsBelow, config.substepsAbove);
        }

        void Update()
        {
            if (input.ResetPressed) resetRequested = true;
        }

        void FixedUpdate()
        {
            EnsureInitialised();
            float dt = Time.fixedDeltaTime;
            if (resetRequested) { resetRequested = false; ResetVehicle(); }

            SampleWheels();
            UpdateKinematics();
            ResolveDriverInput();
            bool handbrake = input.Handbrake;

            if (body.IsSleeping() && (driveInput > 0.01f || brakeInput > 0.01f || handbrake)) body.WakeUp();

            UpdateDriftState(dt);
            UpdateSteering(dt);
            UpdateRearGrip(dt, handbrake);
            UpdateDrivetrain(dt);
            UpdateBrakes(dt, handbrake);
            ApplyAero();
            ApplyAntiRoll();
            ApplyStability(handbrake);
        }

        // ---------------------------------------------------------------- sensing

        void SampleWheels()
        {
            for (int i = 0; i < 4; i++)
            {
                var w = wheels[i];
                grounded[i] = w.GetGroundHit(out WheelHit hit);
                forwardSlip[i] = grounded[i] ? hit.forwardSlip : 0f;
                w.GetWorldPose(out Vector3 pos, out _);
                wheelPos[i] = pos;
                float localY = w.transform.InverseTransformPoint(pos).y;   // 0 = compressed, -distance = extended
                compression[i] = Mathf.Clamp01(1f + localY / config.suspensionDistance);
            }
        }

        void UpdateKinematics()
        {
            Vector3 v = body.linearVelocity;
            ForwardSpeed = Vector3.Dot(v, transform.forward);
            float lateral = Vector3.Dot(v, transform.right);
            Speed = v.magnitude;
            SlipAngle = Speed > 1.5f ? Mathf.Atan2(lateral, Mathf.Abs(ForwardSpeed)) * Mathf.Rad2Deg : 0f;
        }

        // ---------------------------------------------------------------- driver input

        /// <summary>
        /// Maps W/S onto drive and brake. S brakes while moving forward and engages reverse below ~1 m/s;
        /// W brakes while reversing.
        /// </summary>
        void ResolveDriverInput()
        {
            float w = input.Throttle, s = input.Brake;
            const float deadband = 0.05f;
            const float switchSpeed = 1f;

            if (ForwardSpeed > switchSpeed)
            {
                reverseMode = false; driveInput = w; brakeInput = s;
            }
            else if (ForwardSpeed < -switchSpeed)
            {
                reverseMode = true; driveInput = s; brakeInput = w;
            }
            else if (w > deadband && s > deadband)
            {
                driveInput = 0f; brakeInput = Mathf.Max(w, s);
            }
            else if (s > deadband)
            {
                reverseMode = true; driveInput = s; brakeInput = 0f;
            }
            else if (w > deadband)
            {
                reverseMode = false; driveInput = w; brakeInput = 0f;
            }
            else
            {
                driveInput = 0f; brakeInput = 0f;
            }
        }

        // ---------------------------------------------------------------- steering & drift state

        void UpdateDriftState(float dt)
        {
            bool drifting = ForwardSpeed > 3f && Speed > 5f && DriftAngle > config.driftAngleThreshold && driveInput > 0.2f;
            driftBlend = Mathf.MoveTowards(driftBlend, drifting ? 1f : 0f, dt * (drifting ? 6f : 3f));
        }

        void UpdateSteering(float dt)
        {
            float speedT = Mathf.Clamp01(Speed / (config.steerFullSpeedKmh / 3.6f));
            float maxAngle = Mathf.Lerp(config.maxSteerAngle, config.minSteerAngle, Mathf.SmoothStep(0f, 1f, speedT));

            // Smooth keyboard steering: slower build-up at speed, quicker return to centre / countersteer.
            float target = input.Steer;
            bool returning = Mathf.Abs(target) < Mathf.Abs(steerInput) || target * steerInput < 0f;
            float rate = returning ? config.steerReturn : Mathf.Lerp(config.steerRise, config.steerRiseHighSpeed, speedT);
            steerInput = Mathf.MoveTowards(steerInput, target, rate * dt);

            // Gentle countersteer: nudge the wheels toward the direction of travel while drifting forward.
            float assist = 0f;
            if (ForwardSpeed > 2f)
                assist = driftBlend * Mathf.Clamp(SlipAngle * config.countersteerGain, -config.countersteerMax, config.countersteerMax);

            steerAngle = Mathf.Clamp(steerInput * maxAngle + assist, -config.maxSteerAngle, config.maxSteerAngle);
            frontLeft.steerAngle = steerAngle;
            frontRight.steerAngle = steerAngle;
            intendedSteerRad = steerInput * maxAngle * Mathf.Deg2Rad;
        }

        float intendedSteerRad;

        /// <summary>Handbrake drops rear sideways grip at once, then restores it over gripRestoreTime.</summary>
        void UpdateRearGrip(float dt, bool handbrake)
        {
            if (handbrake && Speed > 3f)
                rearGrip = Mathf.MoveTowards(rearGrip, config.handbrakeRearGrip, dt * 20f);
            else
                rearGrip = Mathf.MoveTowards(rearGrip, 1f, dt * (1f - config.handbrakeRearGrip) / Mathf.Max(0.01f, config.gripRestoreTime));

            if (!Mathf.Approximately(rearGrip, appliedRearGrip))
            {
                appliedRearGrip = rearGrip;
                var curve = config.rearSidewaysFriction.ToCurve(rearGrip);
                rearLeft.sidewaysFriction = curve;
                rearRight.sidewaysFriction = curve;
            }
        }

        // ---------------------------------------------------------------- drivetrain & brakes

        void UpdateDrivetrain(float dt)
        {
            float rearRpm = Mathf.Abs(0.5f * (rearLeft.rpm + rearRight.rpm));
            engine.SetReverse(reverseMode);
            engine.Tick(dt, rearRpm, Mathf.Abs(ForwardSpeed), config.rearWheelRadius, driveInput);

            float torque = engine.WheelTorque(driveInput);
            if (reverseMode && torque < 0f && -ForwardSpeed > config.maxReverseSpeedKmh / 3.6f) torque = 0f;

            // Traction control: cut drive torque when the rear wheels spin up. Relaxed while drifting.
            float driveSign = reverseMode ? -1f : 1f;
            float slip = 0f;
            for (int i = RL; i <= RR; i++)
                if (grounded[i]) slip = Mathf.Max(slip, driveSign * forwardSlip[i]);

            float strength = config.tractionControlStrength * Mathf.Lerp(1f, config.driftAssistRelax, driftBlend);
            float target = driveInput > 0.01f
                ? 1f - strength * Mathf.Clamp01((slip - config.tractionControlSlip) / 0.25f)
                : 1f;
            tcFactor = Mathf.MoveTowards(tcFactor, target, dt * (target < tcFactor ? 40f : 6f));

            if (torque * driveSign > 0f) torque *= tcFactor;   // never scale engine braking

            frontLeft.motorTorque = 0f;
            frontRight.motorTorque = 0f;
            rearLeft.motorTorque = torque * 0.5f;
            rearRight.motorTorque = torque * 0.5f;
        }

        void UpdateBrakes(float dt, bool handbrake)
        {
            float moveSign = ForwardSpeed >= 0f ? 1f : -1f;
            bool parked = driveInput < 0.01f && brakeInput < 0.01f && !handbrake && Speed < 1f;
            float park = parked ? config.parkingBrakeTorque : 0f;

            for (int i = 0; i < 4; i++)
            {
                // Simple ABS: release a wheel that is locking up (braking slip beyond the threshold).
                float lockSlip = -forwardSlip[i] * moveSign;
                bool locking = Speed > 3f && grounded[i] && brakeInput > 0.01f && lockSlip > config.absSlipThreshold;
                absFactor[i] = Mathf.MoveTowards(absFactor[i], locking ? 0.2f : 1f, dt * (locking ? 15f : 6f));

                bool front = i < 2;
                float t = brakeInput * (front ? config.frontBrakeTorque : config.rearBrakeTorque) * absFactor[i];
                if (!front && handbrake) t += config.handbrakeTorque;
                wheels[i].brakeTorque = t + park;
            }
        }

        // ---------------------------------------------------------------- aero, anti-roll, stability

        void ApplyAero()
        {
            if (Speed < 0.1f) return;
            float q = 0.5f * config.airDensity * Speed * Speed;
            body.AddForce(-body.linearVelocity / Speed * (q * config.dragArea));
            body.AddForce(-transform.up * (q * config.downforceArea));
        }

        void ApplyAntiRoll()
        {
            ApplyAntiRollAxle(FL, FR, config.frontAntiRoll);
            ApplyAntiRollAxle(RL, RR, config.rearAntiRoll);
        }

        void ApplyAntiRollAxle(int left, int right, float stiffness)
        {
            float force = (compression[left] - compression[right]) * stiffness;
            if (grounded[left]) body.AddForceAtPosition(transform.up * force, wheelPos[left]);
            if (grounded[right]) body.AddForceAtPosition(-transform.up * force, wheelPos[right]);
        }

        /// <summary>
        /// Light yaw damping: only the yaw rate beyond what the steering (limited by grip) asks for is damped,
        /// so it never fights normal cornering. Fades out with the handbrake and while drifting.
        /// </summary>
        void ApplyStability(bool handbrake)
        {
            if (Speed < 3f) return;
            float yawRate = Vector3.Dot(body.angularVelocity, transform.up);
            float gripLimit = config.stabilityLatAccel / Mathf.Max(Speed, 1f);
            float expected = Mathf.Clamp(ForwardSpeed * Mathf.Tan(intendedSteerRad) / wheelBase, -gripLimit, gripLimit);
            float error = yawRate - expected;

            float strength = config.stabilityStrength
                             * Mathf.Lerp(1f, config.driftAssistRelax, driftBlend)
                             * Mathf.InverseLerp(config.handbrakeRearGrip, 1f, rearGrip)
                             * Mathf.Clamp01((Speed - 3f) / 10f);
            body.AddTorque(-transform.up * (error * config.stabilityGain * strength));
        }

        // ---------------------------------------------------------------- reset / teleport

        /// <summary>Upright the car where it is, 0.5 m higher, with zero velocity (R key).</summary>
        public void ResetVehicle()
        {
            Vector3 fwd = Vector3.ProjectOnPlane(transform.forward, Vector3.up);
            if (fwd.sqrMagnitude < 0.05f) fwd = Vector3.ProjectOnPlane(transform.up, Vector3.up);
            if (fwd.sqrMagnitude < 0.05f) fwd = Vector3.forward;
            Teleport(body.position + Vector3.up * 0.5f, Quaternion.LookRotation(fwd.normalized, Vector3.up));
        }

        /// <summary>Moves the car, zeroes velocity and clears wheel and assist state.</summary>
        public void Teleport(Vector3 position, Quaternion rotation)
        {
            // Toggling a WheelCollider clears its internal rolling and slip state.
            foreach (var w in wheels) w.enabled = false;
            body.linearVelocity = Vector3.zero;
            body.angularVelocity = Vector3.zero;
            transform.SetPositionAndRotation(position, rotation);
            body.position = position;
            body.rotation = rotation;
            Physics.SyncTransforms();
            foreach (var w in wheels)
            {
                w.enabled = true;
                w.motorTorque = 0f;
                w.brakeTorque = 0f;
                w.steerAngle = 0f;
            }
            ConfigureSubsteps();

            engine.Reset();
            steerInput = 0f; steerAngle = 0f; tcFactor = 1f; driftBlend = 0f;
            reverseMode = false; rearGrip = 1f; appliedRearGrip = -1f;
            for (int i = 0; i < 4; i++) absFactor[i] = 1f;
            body.WakeUp();
        }
    }
}

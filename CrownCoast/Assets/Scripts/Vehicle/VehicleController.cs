using Redline.World;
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
        readonly float[] absTrim = { 1f, 1f, 1f, 1f };
        readonly bool[] absHolding = new bool[4];
        readonly float[] wheelLoad = new float[4];        // suspension load (N)
        float brakeBlend;   // 0..1, fades the foot-brake bonuses in and out

        // Surface under each wheel. The component is looked up only when the wheel's collider changes.
        readonly Collider[] groundCollider = new Collider[4];
        readonly DrivingSurface[] surface = new DrivingSurface[4];
        readonly float[] grassBlend = new float[4];       // 0 = asphalt, 1 = grass
        readonly float[] appliedSideGrip = { -1f, -1f, -1f, -1f };
        readonly float[] appliedForwardGrip = { -1f, -1f, -1f, -1f };

        float wheelBase = 2.7f;
        float steerInput;        // smoothed driver steering, -1..1
        float steerAngle;        // final front wheel angle (deg)
        float rearGrip = 1f;     // rear sideways stiffness multiplier (handbrake, drift)
        float rearForwardGrip = 1f;
        bool donut, drifting;
        float powerBlend;        // 1 while throttle + handbrake or a held drift: assists off
        float handbrakeArm, driftLowTimer, recoveryTimer;
        float previousDriftAngle, slipRate;
        float driftSide;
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
        /// <summary>Foot brake as the physics sees it, 0..1.</summary>
        public float BrakeInput => brakeInput;
        /// <summary>True while ABS is holding any wheel back.</summary>
        public bool IsAbsActive => absHolding[FL] || absHolding[FR] || absHolding[RL] || absHolding[RR];
        /// <summary>Foot brake applied, or reverse gear selected; never true for the handbrake alone.</summary>
        public bool BrakeLightOn => brakeInput > 0.05f || Gear < 0;
        /// <summary>Drive pedal as the physics sees it, 0..1 (S while reversing).</summary>
        public float DriveInput => driveInput;
        /// <summary>Whether this wheel (FL, FR, RL, RR) touched the ground at the last physics step.</summary>
        public bool WheelGrounded(int wheel) => grounded[wheel];
        public float TractionCutFactor => tcFactor;
        /// <summary>Multiplier on the engine's drive torque. 1 for the player; race rivals use it to catch up.</summary>
        public float PowerScale { get; set; } = 1f;
        public float RearGripScale => rearGrip;
        public bool IsDonut => donut;
        public bool IsHoldingDrift => drifting;
        /// <summary>How much of this wheel (FL, FR, RL, RR) is on grass, 0..1.</summary>
        public float WheelGrass(int wheel) => grassBlend[wheel];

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
            UpdateDriftMode(dt, handbrake);
            UpdateSteering(dt);
            UpdateRearGrip(dt, handbrake);
            UpdateBrakeBlend(dt, handbrake);
            UpdateTyreFriction();
            UpdateDrivetrain(dt);
            UpdateBrakes(dt, handbrake);
            ApplyAero();
            ApplyAirBrake();
            ApplyGrassResistance();
            ApplyAntiRoll();
            ApplyStability(handbrake);
            ApplyDriftAssist(dt, handbrake);
        }

        // ---------------------------------------------------------------- sensing

        void SampleWheels()
        {
            for (int i = 0; i < 4; i++)
            {
                var w = wheels[i];
                grounded[i] = w.GetGroundHit(out WheelHit hit);
                forwardSlip[i] = grounded[i] ? hit.forwardSlip : 0f;
                wheelLoad[i] = grounded[i] ? Mathf.Lerp(wheelLoad[i], hit.force, 0.5f) : 0f;
                if (grounded[i]) SampleSurface(i, hit.collider);
                w.GetWorldPose(out Vector3 pos, out _);
                wheelPos[i] = pos;
                float localY = w.transform.InverseTransformPoint(pos).y;   // 0 = compressed, -distance = extended
                compression[i] = Mathf.Clamp01(1f + localY / config.suspensionDistance);
            }
        }

        /// <summary>Blends toward the surface under the wheel; an airborne wheel keeps its last value.</summary>
        void SampleSurface(int i, Collider ground)
        {
            if (ground != groundCollider[i])
            {
                groundCollider[i] = ground;
                ground.TryGetComponent(out surface[i]);
            }
            float target = surface[i] != null && surface[i].type == SurfaceType.Grass ? 1f : 0f;
            grassBlend[i] = Mathf.MoveTowards(grassBlend[i], target,
                                              Time.fixedDeltaTime / Mathf.Max(0.01f, config.surfaceBlendTime));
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

            // Throttle + handbrake always drives forward, even while the car is swinging round backwards.
            if (input.Handbrake && w > deadband && s <= deadband)
            {
                reverseMode = false; driveInput = w; brakeInput = 0f;
            }
            else if (ForwardSpeed > switchSpeed)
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

        /// <summary>Decides between donut, held drift and normal driving.</summary>
        void UpdateDriftMode(float dt, bool handbrake)
        {
            bool power = handbrake && driveInput > 0.2f && !reverseMode;
            float speedLimit = donut ? config.donutExitSpeedKmh : config.donutMaxSpeedKmh;
            donut = power && Mathf.Abs(input.Steer) > 0.5f && SpeedKmh < speedLimit;

            // A held drift can only be started with the handbrake, so normal cornering is never affected.
            handbrakeArm = handbrake && ForwardSpeed > 3f ? 1.5f : Mathf.Max(0f, handbrakeArm - dt);
            if (!drifting)
            {
                drifting = handbrakeArm > 0f && driveInput > 0.2f && ForwardSpeed > 3f && DriftAngle > config.driftEnterAngle;
                driftSide = Mathf.Sign(SlipAngle);
                driftLowTimer = 0f;
            }
            else
            {
                driftLowTimer = DriftAngle < config.driftExitAngle ? driftLowTimer + dt : 0f;
                if (driveInput < 0.2f || brakeInput > 0.1f || Speed < 5f || ForwardSpeed < 0f || driftLowTimer > 0.3f)
                    drifting = false;
                if (!handbrake && SlipAngle * driftSide < 0f) { drifting = false; handbrakeArm = 0f; }
            }

            bool active = power || drifting;
            powerBlend = Mathf.MoveTowards(powerBlend, active ? 1f : 0f, dt * (active ? 8f : 2f));
            recoveryTimer = active ? 2f : Mathf.Max(0f, recoveryTimer - dt);

            slipRate = Mathf.Lerp(slipRate, (DriftAngle - previousDriftAngle) / dt, 0.3f);
            previousDriftAngle = DriftAngle;
        }

        /// <summary>Capped yaw torques only: the tyres still do the driving, nothing is rotated directly.</summary>
        void ApplyDriftAssist(float dt, bool handbrake)
        {
            float yawRate = Vector3.Dot(body.angularVelocity, transform.up);
            float torque = 0f;

            if (donut)
            {
                float target = Mathf.Sign(input.Steer) * config.donutYawRate;
                torque = Mathf.Clamp((target - yawRate) * config.donutYawGain,
                                     -config.donutYawMaxTorque, config.donutYawMaxTorque);

                Vector3 nose = 0.5f * (wheelPos[FL] + wheelPos[FR]);
                Vector3 drift = Vector3.ProjectOnPlane(body.GetPointVelocity(nose), Vector3.up);
                body.AddForceAtPosition(Vector3.ClampMagnitude(-drift * config.donutPivotDamping, config.donutPivotMaxForce), nose);
            }
            else if (!handbrake)
            {
                // Velocity to the right of the nose means the car is rotating left (negative yaw).
                float turnDir = -Mathf.Sign(SlipAngle);
                if (drifting)
                {
                    float into = steerInput * turnDir;
                    float target = into >= 0f
                        ? config.driftTargetAngle + into * config.driftSteerRange
                        : config.driftTargetAngle * (1f + into);
                    float wanted = (target - DriftAngle) * config.driftYawGain - slipRate * config.driftYawDamping;
                    torque = turnDir * driveInput * Mathf.Clamp(wanted, -config.driftYawMaxTorque, config.driftYawMaxTorque);
                }

                // Progressive damping of a rotation that is still making a big slide bigger.
                if (recoveryTimer > 0f && Speed > 4f && yawRate * turnDir > 0f)
                {
                    float fullAngle = Mathf.Abs(Mathf.Atan2(Vector3.Dot(body.linearVelocity, transform.right), ForwardSpeed)) * Mathf.Rad2Deg;
                    float k = Mathf.InverseLerp(config.spinDampStartAngle, config.spinDampFullAngle, fullAngle);
                    torque -= k * Mathf.Clamp(yawRate * config.spinDampGain, -config.spinDampMaxTorque, config.spinDampMaxTorque);
                }
            }

            if (torque != 0f) body.AddTorque(transform.up * torque);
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
            if (ForwardSpeed > 2f && !donut)
                assist = driftBlend * Mathf.Clamp(SlipAngle * config.countersteerGain, -config.countersteerMax, config.countersteerMax);

            // In a held drift the player's own countersteer replaces the automatic one, so the two don't stack.
            if (drifting) assist *= 1f - Countersteer();

            steerAngle = Mathf.Clamp(steerInput * maxAngle + assist, -config.maxSteerAngle, config.maxSteerAngle);
            frontLeft.steerAngle = steerAngle;
            frontRight.steerAngle = steerAngle;
            intendedSteerRad = steerInput * maxAngle * Mathf.Deg2Rad;
        }

        float intendedSteerRad;

        /// <summary>How hard the driver is steering against the current slide, 0..1.</summary>
        float Countersteer() => Mathf.Clamp01(steerInput * Mathf.Sign(SlipAngle));

        /// <summary>Blends rear grip toward what the current mode wants, so it never snaps in either direction.</summary>
        void UpdateRearGrip(float dt, bool handbrake)
        {
            float side = 1f, forward = 1f;
            if (donut) { side = config.donutRearSideGrip; forward = config.donutRearForwardGrip; }
            else if (handbrake && Speed > 3f) side = config.handbrakeRearGrip;
            // Countersteering hands grip back, which is what straightens the car.
            else if (drifting) side = Mathf.Lerp(config.driftHoldRearGrip, 1f, Countersteer());

            float restore = (1f - config.handbrakeRearGrip) / Mathf.Max(0.01f, config.gripRestoreTime);
            rearGrip = Mathf.MoveTowards(rearGrip, side, dt * (side < rearGrip ? config.gripDropRate : restore));
            rearForwardGrip = Mathf.MoveTowards(rearForwardGrip, forward, dt * (forward < rearForwardGrip ? config.gripDropRate : restore));
        }

        void UpdateBrakeBlend(float dt, bool handbrake)
        {
            bool braking = brakeInput > 0.05f && ForwardSpeed > 1f && !handbrake && !drifting && !donut;
            brakeBlend = Mathf.MoveTowards(brakeBlend, braking ? brakeInput : 0f, dt / Mathf.Max(0.01f, config.brakeBlendTime));
        }

        /// <summary>Forward-only grip bonus under high-speed braking.</summary>
        float BrakeGripBonus() =>
            (config.brakeGripMax - 1f) * brakeBlend
            * Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(config.brakeGripStartKmh, config.brakeGripEndKmh, SpeedKmh));

        /// <summary>Writes each wheel's friction curves: rear drift grip times surface grip, plus the braking bonus.</summary>
        void UpdateTyreFriction()
        {
            for (int i = 0; i < 4; i++)
            {
                bool front = i < 2;
                float onSurface = Mathf.Lerp(1f, config.grassGrip, grassBlend[i]);
                float side = (front ? 1f : rearGrip) * onSurface;
                float grassScale = Mathf.Lerp(1f, config.grassGrip, grassBlend[i]);
                float forward = (front ? 1f : rearForwardGrip) * onSurface * (1f + BrakeGripBonus() * grassScale);

                if (!Mathf.Approximately(side, appliedSideGrip[i]))
                {
                    appliedSideGrip[i] = side;
                    wheels[i].sidewaysFriction = (front ? config.frontSidewaysFriction : config.rearSidewaysFriction).ToCurve(side);
                }
                if (!Mathf.Approximately(forward, appliedForwardGrip[i]))
                {
                    appliedForwardGrip[i] = forward;
                    wheels[i].forwardFriction = config.forwardFriction.ToCurve(forward);
                }
            }
        }

        // ---------------------------------------------------------------- drivetrain & brakes

        void UpdateDrivetrain(float dt)
        {
            float rearRpm = Mathf.Abs(0.5f * (rearLeft.rpm + rearRight.rpm));
            engine.SetReverse(reverseMode);
            engine.Tick(dt, rearRpm, Mathf.Abs(ForwardSpeed), config.rearWheelRadius, driveInput, !input.Handbrake);

            float torque = engine.WheelTorque(driveInput);
            if (reverseMode && torque < 0f && -ForwardSpeed > config.maxReverseSpeedKmh / 3.6f) torque = 0f;

            // Traction control: cut drive torque when the rear wheels spin up. Relaxed while drifting.
            float driveSign = reverseMode ? -1f : 1f;
            float slip = 0f;
            for (int i = RL; i <= RR; i++)
                if (grounded[i]) slip = Mathf.Max(slip, driveSign * forwardSlip[i]);

            float strength = config.tractionControlStrength * Mathf.Lerp(1f, config.driftAssistRelax, driftBlend) * (1f - powerBlend);
            float target = driveInput > 0.01f
                ? 1f - strength * Mathf.Clamp01((slip - config.tractionControlSlip) / 0.25f)
                : 1f;
            tcFactor = Mathf.MoveTowards(tcFactor, target, dt * (target < tcFactor ? 40f : 6f));

            if (torque * driveSign > 0f) torque *= tcFactor * PowerScale;   // never scale engine braking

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

            float boost = Mathf.Lerp(1f, config.brakeBoostMax,
                                     Mathf.InverseLerp(config.brakeBoostStartKmh, config.brakeBoostEndKmh, SpeedKmh));
            // With the throttle held the rear must keep turning: partial brake, or none in a donut.
            float handbrakeTorque = donut ? 0f
                : config.handbrakeTorque * (driveInput > 0.2f && !reverseMode ? config.powerHandbrakeBrake : 1f);

            for (int i = 0; i < 4; i++)
            {
                bool front = i < 2;
                float t = brakeInput * boost * (front ? config.frontBrakeTorque : config.rearBrakeTorque);
                t = ApplyAbs(i, t, moveSign, dt);
                if (!front && handbrake) t += handbrakeTorque;
                wheels[i].brakeTorque = t + park;
            }
        }

        /// <summary>
        /// Per-wheel ABS. The foot brake is capped at what the tyre can take under its current load, and the cap is
        /// trimmed continuously to hold the slip near the grip peak, so it never switches on and off.
        /// </summary>
        float ApplyAbs(int i, float requested, float moveSign, float dt)
        {
            absHolding[i] = false;
            if (requested <= 0f || Speed <= 3f || !grounded[i])
            {
                absTrim[i] = 1f;
                return requested;
            }

            float error = Mathf.Clamp((config.absSlipThreshold + forwardSlip[i] * moveSign) / config.absSlipThreshold, -1f, 1f);
            float rate = error < 0f ? config.absReleaseRate : config.absReapplyRate;
            absTrim[i] = Mathf.Clamp(absTrim[i] + error * rate * dt, config.absTrimMin, config.absTrimMax);

            float peakGrip = config.forwardFriction.extremumValue * config.forwardFriction.stiffness * appliedForwardGrip[i];
            float cap = wheelLoad[i] * wheels[i].radius * peakGrip * absTrim[i] * Mathf.Lerp(1f, config.absGrassScale, grassBlend[i]);
            if (cap >= requested) return requested;
            absHolding[i] = true;
            return cap;
        }

        // ---------------------------------------------------------------- aero, anti-roll, stability

        void ApplyAero()
        {
            if (Speed < 0.1f) return;
            float q = 0.5f * config.airDensity * Speed * Speed;
            body.AddForce(-body.linearVelocity / Speed * (q * config.dragArea));
            body.AddForce(-transform.up * (q * config.downforceArea));
        }

        /// <summary>Extra drag and downforce while braking fast, both at the centre of mass so the car doesn't pitch.</summary>
        void ApplyAirBrake()
        {
            float amount = brakeBlend * Mathf.InverseLerp(config.airBrakeStartKmh, config.airBrakeFullKmh, SpeedKmh);
            if (amount <= 0f) return;
            float onGrass = 0.25f * (grassBlend[FL] + grassBlend[FR] + grassBlend[RL] + grassBlend[RR]);
            amount *= Mathf.Lerp(1f, config.grassGrip, onGrass);

            float q = 0.5f * config.airDensity * Speed * Speed * amount;
            body.AddForce(-body.linearVelocity / Speed * (q * config.airBrakeDragArea));
            body.AddForce(-transform.up * (q * config.airBrakeDownforceArea));
        }

        /// <summary>Drag through the centre of mass, so it slows the car without turning it.</summary>
        void ApplyGrassResistance()
        {
            float onGrass = 0f;
            for (int i = 0; i < 4; i++)
                if (grounded[i]) onGrass += 0.25f * grassBlend[i];

            Vector3 velocity = Vector3.ProjectOnPlane(body.linearVelocity, Vector3.up);
            float speed = velocity.magnitude;
            if (onGrass <= 0f || speed < 0.1f) return;

            float force = Mathf.Min(config.grassMaxResistance,
                                    config.grassRollingResistance + config.grassDragPerSpeedSq * speed * speed);
            // Fades out below 2 m/s so it can't jitter a car that is nearly stopped.
            body.AddForce(-velocity / speed * (force * onGrass * Mathf.Clamp01(speed / 2f)));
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
                             * Mathf.Clamp01((Speed - 3f) / 10f)
                             * (1f - powerBlend);
            // Under braking the rear is light, so excess yaw gets extra damping (brakeBlend is 0 with the handbrake or drifting).
            float gain = config.stabilityGain * strength + config.brakeStabilityGain * brakeBlend;
            body.AddTorque(-transform.up * (error * gain));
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
            reverseMode = false; rearGrip = 1f; rearForwardGrip = 1f;
            donut = false; drifting = false; powerBlend = 0f; brakeBlend = 0f;
            handbrakeArm = 0f; driftLowTimer = 0f; recoveryTimer = 0f; previousDriftAngle = 0f; slipRate = 0f;
            for (int i = 0; i < 4; i++)
            {
                absTrim[i] = 1f;
                absHolding[i] = false;
                wheelLoad[i] = 0f;
                grassBlend[i] = 0f;
                appliedSideGrip[i] = appliedForwardGrip[i] = -1f;
            }
            body.WakeUp();
        }
    }
}

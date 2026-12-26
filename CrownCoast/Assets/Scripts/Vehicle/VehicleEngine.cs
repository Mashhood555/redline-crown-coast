using UnityEngine;

namespace Redline.Vehicle
{
    /// <summary>
    /// Engine torque, RPM and automatic gearbox. Plain C# so it has no scene dependencies;
    /// the VehicleController feeds it wheel speed and throttle every physics step.
    /// </summary>
    public class VehicleEngine
    {
        readonly VehicleConfig cfg;
        float shiftTimer;
        float timeInGear;

        /// <summary>-1 = reverse, 1..N = forward gears.</summary>
        public int Gear { get; private set; } = 1;
        public float Rpm { get; private set; }
        public bool IsShifting => shiftTimer > 0f;
        public float TotalRatio => GearRatio(Gear) * cfg.finalDrive;

        public VehicleEngine(VehicleConfig config)
        {
            cfg = config;
            Reset();
        }

        public void Reset()
        {
            Gear = 1;
            Rpm = cfg.idleRpm;
            shiftTimer = 0f;
            timeInGear = 0f;
        }

        float GearRatio(int gear) => gear < 0 ? cfg.reverseRatio : cfg.forwardGears[gear - 1];

        /// <summary>Selects reverse or first gear (only called when the car is nearly stopped or already moving that way).</summary>
        public void SetReverse(bool reverse)
        {
            if (reverse && Gear >= 0) { Gear = -1; timeInGear = 0f; }
            else if (!reverse && Gear < 0) { Gear = 1; timeInGear = 0f; }
        }

        /// <param name="drivenWheelRpm">Absolute average RPM of the driven wheels.</param>
        /// <param name="speed">Absolute vehicle speed (m/s). Downshifts use this; upshifts also need it to be near the
        /// shift point, so a burnout never triggers one.</param>
        /// <param name="wheelRadius">Driven wheel radius (m).</param>
        public void Tick(float dt, float drivenWheelRpm, float speed, float wheelRadius, float throttle, bool allowUpshift)
        {
            timeInGear += dt;
            if (shiftTimer > 0f) shiftTimer -= dt;

            float ratio = TotalRatio;

            // Clutch model: at launch the engine holds a throttle-dependent RPM until the wheels catch up.
            float clutchRpm = Mathf.Lerp(cfg.idleRpm, cfg.launchRpm, throttle);
            Rpm = Mathf.Clamp(Mathf.Max(drivenWheelRpm * ratio, clutchRpm), cfg.idleRpm, cfg.limiterRpm);

            if (Gear > 0 && shiftTimer <= 0f && timeInGear >= cfg.minTimeInGear)
            {
                float speedRpm = speed / wheelRadius * 60f / (2f * Mathf.PI) * ratio;
                // Upshift on what the engine is really doing (wheel slip included), before it reaches the limiter.
                bool revvedOut = Mathf.Max(drivenWheelRpm * ratio, speedRpm) >= cfg.shiftUpRpm
                                 && speedRpm >= cfg.shiftUpRpm * cfg.upshiftMinRoadFraction;
                if (allowUpshift && Gear < cfg.forwardGears.Length && revvedOut)
                {
                    Shift(+1);
                }
                else if (Gear > 1 && speedRpm < cfg.shiftDownRpm)
                {
                    // Only downshift if the lower gear will not land near the upshift point (anti-hunting).
                    float rpmAfter = speedRpm * GearRatio(Gear - 1) / GearRatio(Gear);
                    if (rpmAfter < cfg.shiftUpRpm - 800f) Shift(-1);
                }
            }
        }

        void Shift(int dir)
        {
            Gear += dir;
            shiftTimer = cfg.shiftTime;
            timeInGear = 0f;
        }

        /// <summary>Engine torque (Nm) at the crank, negative when engine braking.</summary>
        public float CrankTorque(float throttle)
        {
            if (IsShifting) return 0f;
            float rpmFrac = Mathf.Clamp01((Rpm - cfg.idleRpm) / (cfg.limiterRpm - cfg.idleRpm));
            float drive = cfg.torqueCurve.Evaluate(Rpm) * throttle;
            // Soft rev limiter: torque fades out over the last 150 rpm.
            drive *= Mathf.Clamp01((cfg.limiterRpm - Rpm) / 150f);
            float brake = cfg.engineBrakeTorque * rpmFrac * (1f - throttle);
            return drive - brake;
        }

        /// <summary>Total torque at the driven wheels (Nm). Negative = reverse drive.</summary>
        public float WheelTorque(float throttle)
        {
            float t = CrankTorque(throttle) * TotalRatio * cfg.drivetrainEfficiency;
            return Gear < 0 ? -t : t;
        }
    }
}

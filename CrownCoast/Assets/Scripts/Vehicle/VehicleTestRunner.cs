#if UNITY_EDITOR
using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using Redline.World;
using UnityEditor;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;

namespace Redline.Vehicle
{
    /// <summary>
    /// Editor-only automated driving tests, started from REDLINE/Run Vehicle Tests. Drives the car through
    /// VehicleInput's override, writes ../SourceAssets/Exports/vehicle_tests.txt and leaves Play Mode.
    /// </summary>
    public class VehicleTestRunner : MonoBehaviour
    {
        const float FastTimeScale = 4f;   // fixedDeltaTime is unchanged, so the physics is identical

        VehicleController car;
        VehicleCamera cam;
        VehicleInput input;
        SkidmarkRenderer skid;
        StreamWriter file;
        readonly List<string> rows = new List<string>();
        readonly WaitForFixedUpdate step = new WaitForFixedUpdate();
        bool previousRunInBackground;
        int errors;

        public void Begin(VehicleController vehicle, VehicleCamera camera)
        {
            car = vehicle;
            cam = camera;
            input = car.GetComponent<VehicleInput>();
            skid = car.GetComponent<SkidmarkRenderer>();
            previousRunInBackground = Application.runInBackground;
            Application.runInBackground = true;
            Application.logMessageReceived += CountErrors;

            string path = Path.GetFullPath(Path.Combine(Application.dataPath, "../../SourceAssets/Exports/vehicle_tests.txt"));
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            file = new StreamWriter(path) { AutoFlush = true };
            StartCoroutine(RunAll());
        }

        void OnDestroy()
        {
            Application.logMessageReceived -= CountErrors;
            Application.runInBackground = previousRunInBackground;
            Time.timeScale = 1f;
            Time.captureFramerate = 0;
            if (input != null) input.ClearOverride();
            file?.Dispose();
        }

        void CountErrors(string message, string stack, LogType type)
        {
            if (type != LogType.Error && type != LogType.Exception && type != LogType.Assert) return;
            errors++;
            file?.WriteLine("  CONSOLE " + type + ": " + message);
        }

        IEnumerator RunAll()
        {
            Log("fixedDeltaTime=" + F(Time.fixedDeltaTime, 3));
            Time.timeScale = FastTimeScale;
            // The handling tests turn off the straight. They run with the ground set to asphalt, so they
            // measure the same asphalt behaviour as before grass existed.
            SetGround(SurfaceType.Asphalt);
            yield return Guard("Rest / wheels", Rest(), 20f);
            yield return Guard("Acceleration and gears", Acceleration(), 120f);
            yield return Guard("Braking 100-0", Braking(100f, 29f, 24f), 40f);
            yield return Guard("Braking 200-0", Braking(200f, 75f, 0f), 60f);
            yield return Guard("Braking 300-0", Braking(300f, 145f, 0f), 90f);
            yield return Guard("Full braking with half steering at 200", BrakeAndSteer(), 60f);
            yield return Guard("Light braking into a corner at 120", CornerBraking(), 60f);
            yield return Guard("Full steering at 100", Steering(), 60f);
            yield return Guard("Reverse", Reverse(), 30f);
            yield return Guard("Donut", Donut(), 20f);
            yield return Guard("Handbrake tap", HandbrakeTap(), 45f);
            yield return Guard("Held drift", HeldDrift(), 60f);
            yield return Guard("Handbrake + full lock 2 s", FullLock(), 45f);
            yield return Guard("Handbrake without throttle", LockedTurn(), 45f);
            yield return Guard("Gentle driving", Gentle(), 45f);
            SetGround(SurfaceType.Grass);
            yield return Guard("Long straight 2500 m", LongStraight(), 100f);
            yield return Guard("Grass full throttle", GrassThrottle(), 60f);
            yield return Guard("Asphalt to grass at 100", GrassCrossing(), 30f);
            yield return Guard("Grass tyre marks", GrassDonut(), 20f);
            yield return Guard("Grass braking 100-0", GrassBraking(), 40f);
            Time.timeScale = 1f;
            yield return Guard("Brake input delay (S key)", BrakeDelay(), 20f);
            yield return Guard("Brake lights", BrakeLights(), 40f);
            yield return Guard("Reset", ResetTest(), 20f);
            yield return Guard("Camera switch", CameraSwitch(), 20f);
            yield return Guard("Speed camera", SpeedCamera(), 60f);
            yield return Guard("Audio listeners", Listeners(), 5f);
            yield return Guard("Audio import and clips", AudioImports(), 10f);
            yield return Guard("Engine layers", EngineLayers(), 40f);
            yield return Guard("Upshift, lift-off pops and rpm tracking", ShiftAndPops(), 90f);
            yield return Guard("Squeal in normal driving", SquealNormal(), 45f);
            yield return Guard("Squeal in the donut", SquealDonut(), 25f);
            yield return Guard("Squeal in a held drift", SquealDrift(), 45f);
            yield return Guard("Squeal on grass", SquealGrass(), 25f);
            yield return Guard("Wind and cockpit filter", WindAndCockpit(), 60f);
            yield return Guard("Output peak", OutputPeak(), 70f);

            Log("== SUMMARY (test | target | measured | result) ==");
            foreach (string row in rows) Log(row);
            Log("Console errors during run: " + errors);
            Log("RUN COMPLETE");
            EditorApplication.isPlaying = false;
        }

        /// <summary>Runs one test with a time limit; a timeout or exception is reported as NOT TESTED.</summary>
        IEnumerator Guard(string name, IEnumerator test, float limit)
        {
            Log("== " + name.ToUpperInvariant() + " ==");
            var stack = new Stack<IEnumerator>();
            stack.Push(test);
            float start = Time.time, realStart = Time.realtimeSinceStartup;
            while (stack.Count > 0)
            {
                bool moved;
                try { moved = stack.Peek().MoveNext(); }
                catch (Exception e) { rows.Add(name + " | - | NOT TESTED (" + e.Message + ") | -"); Log("  NOT TESTED: " + e); break; }
                if (!moved) { stack.Pop(); continue; }
                if (stack.Peek().Current is IEnumerator nested) { stack.Push(nested); continue; }
                if (Time.time - start > limit || Time.realtimeSinceStartup - realStart > limit)
                {
                    rows.Add(name + " | - | NOT TESTED (time limit) | -");
                    Log("  NOT TESTED: time limit");
                    break;
                }
                yield return stack.Peek().Current;
            }
            Time.captureFramerate = 0;
            input.ClearOverride();
        }

        // ---------------------------------------------------------------- helpers

        void Log(string line) => file.WriteLine(line);
        static string F(float v, int decimals = 1) => v.ToString("F" + decimals, CultureInfo.InvariantCulture);

        void Result(string test, string target, string measured, bool pass)
        {
            rows.Add($"{test} | {target} | {measured} | {(pass ? "PASS" : "FAIL")}");
            Log($"  {test}: {measured}");
        }

        void Drive(float throttle, float brake = 0f, float steer = 0f, bool handbrake = false) =>
            input.SetOverride(throttle, brake, steer, handbrake);

        /// <summary>Signed angle from the nose to the velocity over the full circle (deg), so a spin reads above 90.</summary>
        float FullSlip()
        {
            Vector3 v = car.Body.linearVelocity;
            if (v.magnitude < 1.5f) return 0f;
            return Mathf.Atan2(Vector3.Dot(v, car.transform.right), Vector3.Dot(v, car.transform.forward)) * Mathf.Rad2Deg;
        }

        /// <summary>Moves the car back down the straight without disturbing its motion.</summary>
        void Wrap()
        {
            if (car.Body.position.z < 700f) return;
            Vector3 p = car.Body.position - new Vector3(0f, 0f, 600f);
            car.Body.position = p;
            car.transform.position = p;
            Physics.SyncTransforms();
        }

        IEnumerator Wait(float seconds)
        {
            for (float end = Time.time + seconds; Time.time < end;) yield return step;
        }

        IEnumerator Place(float x, float z, float yaw = 0f)
        {
            Drive(0f);
            car.Teleport(new Vector3(x, 0.02f, z), Quaternion.Euler(0f, yaw, 0f));
            yield return Wait(1.2f);
        }

        IEnumerator Cruise(float kmh)
        {
            float stable = 0f, end = Time.time + 25f;
            while (stable < 1f && Time.time < end)
            {
                Drive(Mathf.Clamp01((kmh - car.SpeedKmh) * 0.25f + 0.2f));
                Wrap();
                yield return step;
                stable = Mathf.Abs(car.SpeedKmh - kmh) < 2f ? stable + Time.fixedDeltaTime : 0f;
            }
            if (stable < 1f) throw new Exception("could not cruise at " + kmh);
        }

        void SetGround(SurfaceType type)
        {
            foreach (GameObject root in gameObject.scene.GetRootGameObjects())
                foreach (DrivingSurface surface in root.GetComponentsInChildren<DrivingSurface>())
                    if (surface.name == "Ground") { surface.type = type; return; }
            throw new Exception("no Ground DrivingSurface in the scene");
        }

        float Grass() => 0.25f * (car.WheelGrass(0) + car.WheelGrass(1) + car.WheelGrass(2) + car.WheelGrass(3));

        // ---------------------------------------------------------------- tests

        IEnumerator Rest()
        {
            yield return Place(0f, -6f);
            yield return Wait(3f);
            Rigidbody body = car.Body;
            foreach (WheelCollider w in car.GetComponentsInChildren<WheelCollider>())
            {
                w.GetGroundHit(out WheelHit hit);
                Log($"  {w.name} x={F(w.transform.localPosition.x, 4)} load={F(hit.force, 0)} N sprung={F(w.sprungMass, 1)} kg");
            }
            Log($"  roll {F(Mathf.DeltaAngle(0f, car.transform.eulerAngles.z), 3)} deg, com {body.centerOfMass.ToString("F4")}, " +
                $"inertia {body.inertiaTensor.ToString("F0")} rot {body.inertiaTensorRotation.eulerAngles.ToString("F2")}");
        }

        IEnumerator Acceleration()
        {
            yield return Place(0f, -6f);
            float t0 = Time.time, t100 = -1f, t200 = -1f, top = 0f, plateauSpeed = 0f, plateauTime = 0f;
            float distance = 0f, x800 = 0f, x15 = 0f, maxX = 0f, minTc = 1f, tcCutTime = 0f, nextPrint = 0f;
            int lastGear = 1, maxGear = 1, downshifts = 0, limiterTicks = 0;
            var shifts = new StringBuilder();
            float lastRpm = 0f;
            float limiter = car.Config.limiterRpm;

            while (true)
            {
                Drive(1f);
                yield return step;
                float t = Time.time - t0, kmh = car.SpeedKmh, dt = Time.fixedDeltaTime;
                distance += car.Speed * dt;
                Vector3 p = car.Body.position;
                if (distance <= 800f) { x800 = p.x; maxX = Mathf.Max(maxX, Mathf.Abs(p.x)); }
                if (t <= 15f) x15 = p.x;
                if (car.Gear != lastGear)
                {
                    if (car.Gear > lastGear) shifts.Append($" {lastGear}>{car.Gear}@{F(lastRpm, 0)}rpm/{F(kmh, 0)}kmh");
                    else downshifts++;
                    lastGear = car.Gear;
                    maxGear = Mathf.Max(maxGear, lastGear);
                }
                lastRpm = car.Rpm;
                if (car.Rpm > limiter - 100f) limiterTicks++;
                if (kmh > 100f)
                {
                    minTc = Mathf.Min(minTc, car.TractionCutFactor);
                    if (car.TractionCutFactor < 0.99f) tcCutTime += dt;
                }
                if (t100 < 0f && kmh >= 100f) t100 = t;
                if (t200 < 0f && kmh >= 200f) t200 = t;
                top = Mathf.Max(top, kmh);
                if (t >= nextPrint) { Log($"  t={F(t, 0)}s {F(kmh)} km/h gear {car.Gear} rpm {F(car.Rpm, 0)} x={F(p.x, 2)}"); nextPrint += 5f; }
                Wrap();

                plateauTime += dt;
                if (plateauTime >= 4f)
                {
                    if (kmh - plateauSpeed < 0.5f && distance > 800f) break;
                    plateauSpeed = kmh; plateauTime = 0f;
                }
                if (t > 90f) break;
            }

            Log("  upshifts:" + shifts);
            Log($"  time above TC threshold >100 km/h: {F(tcCutTime, 2)} s, min TC factor >100 km/h {F(minTc, 2)}");
            Log($"  sideways: x={F(x15, 2)} m at 15 s, x={F(x800, 2)} m at 800 m, max |x| {F(maxX, 2)} m");
            Result("0-100 km/h", "3.0-3.6 s", t100 < 0f ? "not reached" : F(t100, 2) + " s", t100 >= 3f && t100 <= 3.6f);
            Result("0-200 km/h", "< 9.5 s", t200 < 0f ? "not reached" : F(t200, 2) + " s", t200 > 0f && t200 < 9.5f);
            Result("Gears used", "7", maxGear.ToString(), maxGear == 7);
            Result("Downshifts at full throttle", "0", downshifts.ToString(), downshifts == 0);
            Result("Time on limiter", "~0 s", F(limiterTicks * Time.fixedDeltaTime, 2) + " s", limiterTicks * Time.fixedDeltaTime < 0.5f);
            Result("Top speed", "> 310 km/h", F(top) + " km/h", top > 310f);
            Result("Sideways over 800 m", "< 1.5 m", F(maxX, 2) + " m", maxX < 1.5f);
        }

        /// <summary>Spawn to the 2500 m marker flat out, then a full stop, with no wrapping.</summary>
        IEnumerator LongStraight()
        {
            const float spawnZ = -6f, barrierZ = 2900f, noseLength = 2.5f;
            yield return Place(0f, spawnZ);
            int lastGear = 1, downshifts = 0;
            float seventhAt = -1f, maxX = 0f, maxGrass = 0f, topShiftKmh = 0f, t0 = Time.time;
            while (car.Body.position.z < 2500f)
            {
                Drive(1f);
                yield return step;
                Vector3 p = car.Body.position;
                maxX = Mathf.Max(maxX, Mathf.Abs(p.x));
                maxGrass = Mathf.Max(maxGrass, Grass());
                if (car.Gear != lastGear)
                {
                    if (car.Gear < lastGear) downshifts++;
                    Log($"  {lastGear}>{car.Gear} at {F(car.SpeedKmh)} km/h, {F(p.z - spawnZ, 0)} m from spawn, t={F(Time.time - t0, 2)} s");
                    if (car.Gear == 7 && seventhAt < 0f) { seventhAt = p.z - spawnZ; topShiftKmh = car.SpeedKmh; }
                    lastGear = car.Gear;
                }
            }
            float finalKmh = car.SpeedKmh, brakeZ = car.Body.position.z;
            while (car.ForwardSpeed > 0.5f)
            {
                Drive(0f, 1f);
                yield return step;
                maxX = Mathf.Max(maxX, Mathf.Abs(car.Body.position.x));
            }
            float stopZ = car.Body.position.z;

            Result("6>7 upshift speed", "255-270 km/h", topShiftKmh > 0f ? F(topShiftKmh) + " km/h" : "no 7th", topShiftKmh >= 255f && topShiftKmh <= 270f);
            Result("7th gear reached", "< 1500 m", seventhAt < 0f ? "not reached" : F(seventhAt, 0) + " m", seventhAt > 0f && seventhAt < 1500f);
            Result("2500 m run downshifts", "0", downshifts.ToString(), downshifts == 0);
            Result("Speed at 2500 m marker", "recorded", $"{F(finalKmh)} km/h gear {lastGear}", true);
            Result("Stop before end barrier", "nose short of z 2900",
                   $"braked {F(stopZ - brakeZ, 0)} m, stopped at z {F(stopZ, 0)}, {F(barrierZ - stopZ - noseLength, 0)} m spare",
                   stopZ + noseLength < barrierZ);
            Result("2500 m run stays on asphalt", "|x| < 9 m, no grass", $"max |x| {F(maxX, 2)} m, grass {F(maxGrass, 2)}", maxX < 9f && maxGrass <= 0f);
        }

        IEnumerator GrassThrottle()
        {
            yield return Place(-300f, -6f);
            int lastGear = 1, downshifts = 0;
            float t0 = Time.time, nextPrint = 0f, kmhAt10 = 0f;
            var gears = new StringBuilder("1");
            while (Time.time - t0 < 15f)
            {
                Drive(1f);
                yield return step;
                float t = Time.time - t0;
                if (car.Gear != lastGear)
                {
                    if (car.Gear < lastGear) downshifts++;
                    lastGear = car.Gear;
                    gears.Append($" > {lastGear}@{F(car.SpeedKmh, 0)}");
                }
                if (t < 10f) kmhAt10 = car.SpeedKmh;
                if (t >= nextPrint) { Log($"  t={F(t, 0)} {F(car.SpeedKmh)} km/h gear {car.Gear} rpm {F(car.Rpm, 0)} grass {F(Grass(), 2)}"); nextPrint += 3f; }
            }
            Result("Grass speed after 15 s", "recorded", $"{F(car.SpeedKmh)} km/h ({F(kmhAt10)} at 10 s)", true);
            float kmhAt15 = car.SpeedKmh;
            while (Time.time - t0 < 35f)
            {
                Drive(1f);
                yield return step;
                if (car.Gear < lastGear) downshifts++;
                if (car.Gear > lastGear) gears.Append($" > {car.Gear}@{F(car.SpeedKmh, 0)}");
                lastGear = car.Gear;
                if (Time.time - t0 >= nextPrint) { Log($"  t={F(Time.time - t0, 0)} {F(car.SpeedKmh)} km/h gear {car.Gear} rpm {F(car.Rpm, 0)}"); nextPrint += 5f; }
            }
            Result("Grass top speed (35 s)", "110-130 km/h", $"{F(car.SpeedKmh)} km/h ({F(car.SpeedKmh - kmhAt15)} more than at 15 s)", car.SpeedKmh >= 110f && car.SpeedKmh <= 130f);
            Result("Grass gearbox", "shifts up, no downshifts", $"{gears} km/h, {downshifts} downshifts", lastGear > 1 && downshifts == 0);
        }

        /// <summary>Leaves the east edge of the straight at a shallow angle with the wheel untouched.</summary>
        IEnumerator GrassCrossing()
        {
            yield return Place(-6f, 200f, 8f);
            car.Body.linearVelocity = car.transform.forward * (100f / 3.6f);
            float yaw = car.transform.eulerAngles.y, edgeKmh = -1f, maxSlip = 0f, maxTurn = 0f, maxBounce = 0f, t0 = Time.time;
            while (Time.time - t0 < 7f)
            {
                Drive(Mathf.Clamp01((100f - car.SpeedKmh) * 0.25f + 0.2f));
                yield return step;
                if (Time.time - t0 < 1f) continue;   // wheels spinning up after the launch
                if (edgeKmh < 0f && Grass() > 0f) edgeKmh = car.SpeedKmh;
                maxSlip = Mathf.Max(maxSlip, Mathf.Abs(FullSlip()));
                maxTurn = Mathf.Max(maxTurn, Mathf.Abs(Mathf.DeltaAngle(yaw, car.transform.eulerAngles.y)));
                maxBounce = Mathf.Max(maxBounce, Mathf.Abs(car.Body.linearVelocity.y));
            }
            Result("Cross to grass, no steering", "at ~100 km/h, slip and heading < 5 deg",
                   $"edge at {F(edgeKmh)} km/h, peak slip {F(maxSlip)} deg, heading change {F(maxTurn)} deg, end grass {F(Grass(), 2)}",
                   Mathf.Abs(edgeKmh - 100f) < 5f && Grass() > 0.99f && maxSlip < 5f && maxTurn < 5f);
            Result("Road edge bump", "vertical speed < 0.1 m/s", F(maxBounce, 3) + " m/s", maxBounce < 0.1f);
        }

        IEnumerator GrassDonut()
        {
            yield return Place(-300f, 100f);
            int marks = skid.SectionsWritten;
            for (float end = Time.time + 4f; Time.time < end;) { Drive(1f, 0f, 1f, true); yield return step; }
            Result("Grass tyre marks (colour: check by eye)", "> 0", (skid.SectionsWritten - marks) + " sections", skid.SectionsWritten > marks);
        }

        float asphaltStop100;

        IEnumerator Braking(float from, float maxDistance, float minDistance)
        {
            yield return Place(0f, -6f);
            while (car.SpeedKmh < from + 1f) { Drive(1f); Wrap(); yield return step; }
            WheelCollider[] wheels = car.GetComponentsInChildren<WheelCollider>();
            float distance = 0f, maxYaw = 0f, startX = 0f, maxX = 0f, maxSlip = 0f, dive = 0f;
            float startPitch = Mathf.DeltaAngle(0f, car.transform.eulerAngles.x);
            int airborne = 0, steps = 0, absSteps = 0;
            bool measuring = false;
            while (car.ForwardSpeed > 1f)
            {
                Drive(0f, 1f);
                yield return step;
                if (!measuring && car.SpeedKmh <= from) { measuring = true; startX = car.Body.position.x; }
                dive = Mathf.Max(dive, Mathf.DeltaAngle(startPitch, car.transform.eulerAngles.x));
                if (measuring)
                {
                    distance += car.Speed * Time.fixedDeltaTime;
                    maxX = Mathf.Max(maxX, Mathf.Abs(car.Body.position.x - startX));
                    maxYaw = Mathf.Max(maxYaw, Mathf.Abs(car.Body.angularVelocity.y));
                    if (car.Speed > 3f) maxSlip = Mathf.Max(maxSlip, Mathf.Abs(FullSlip()));
                    foreach (WheelCollider w in wheels) if (!w.isGrounded) airborne++;
                    steps++;
                    if (car.IsAbsActive) absSteps++;
                }
                Wrap();
            }
            if (from == 100f) asphaltStop100 = distance;
            string target = (minDistance > 0f ? $"{F(minDistance, 0)}-{F(maxDistance, 0)} m" : $"< {F(maxDistance, 0)} m") + ", straight";
            Result($"{F(from, 0)}-0 km/h", target,
                   $"{F(distance)} m, sideways {F(maxX, 2)} m, slip {F(maxSlip)} deg, yaw {F(maxYaw, 3)} rad/s, airborne wheel steps {airborne}, " +
                   $"ABS {F(100f * absSteps / Mathf.Max(1, steps), 0)} %, nose dive {F(dive, 2)} deg",
                   distance >= minDistance && distance <= maxDistance && maxX < 0.5f && maxYaw < 0.1f && airborne == 0);
        }

        /// <summary>Off the straight (ground set to asphalt), so there is room to turn.</summary>
        IEnumerator BrakeAndSteer()
        {
            yield return Place(-300f, -350f);
            while (car.SpeedKmh < 201f) { Drive(1f); yield return step; }
            float yaw = car.transform.eulerAngles.y, turned = 0f, peak = 0f, t0 = Time.time;
            while (car.Speed > 3f && Time.time - t0 < 10f)
            {
                Drive(0f, 1f, 0.5f);
                yield return step;
                peak = Mathf.Max(peak, Mathf.Abs(FullSlip()));
                float now = car.transform.eulerAngles.y;
                turned += Mathf.DeltaAngle(yaw, now);
                yaw = now;
            }
            Result("200 full brake + half steer", "turns, slip < 15 deg", $"turned {F(turned, 0)} deg, peak slip {F(peak)} deg",
                   turned > 15f && peak < 15f);
        }

        IEnumerator CornerBraking()
        {
            yield return Place(-300f, -200f);
            yield return Cruise(120f);
            float peak = 0f, yawBefore = 0f, yawBraking = 0f;
            for (float end = Time.time + 1.5f; Time.time < end;) { Drive(0.5f, 0f, 0.3f); yield return step; }
            yawBefore = Mathf.Abs(car.Body.angularVelocity.y);
            for (float end = Time.time + 2f; Time.time < end;)
            {
                Drive(0f, 0.3f, 0.3f);
                yield return step;
                peak = Mathf.Max(peak, Mathf.Abs(FullSlip()));
                yawBraking = Mathf.Max(yawBraking, Mathf.Abs(car.Body.angularVelocity.y));
            }
            Result("Light brake into corner at 120", "no snap or spin: slip < 15 deg, yaw < 1.2 rad/s",
                   $"peak slip {F(peak)} deg, yaw {F(yawBefore, 2)} -> max {F(yawBraking, 2)} rad/s, end {F(car.SpeedKmh, 0)} km/h",
                   peak < 15f && yawBraking < 1.2f);
        }

        IEnumerator GrassBraking()
        {
            yield return Place(-300f, -200f);
            car.Body.linearVelocity = car.transform.forward * (115f / 3.6f);
            Drive(0.2f);
            yield return step;   // so the speed telemetry sees the new velocity
            while (car.SpeedKmh > 104f) { Drive(0.2f); yield return step; }   // wheels spin up, car settles
            float distance = 0f, peak = 0f, t0 = Time.time;
            while (car.ForwardSpeed > 1f && Time.time - t0 < 15f)
            {
                Drive(0f, 1f);
                yield return step;
                if (car.SpeedKmh <= 100f) distance += car.Speed * Time.fixedDeltaTime;
                if (car.Speed > 3f) peak = Mathf.Max(peak, Mathf.Abs(FullSlip()));
            }
            Result("Grass 100-0 km/h", "clearly longer than asphalt (> 1.4x), no spin",
                   $"{F(distance)} m ({F(distance / Mathf.Max(1f, asphaltStop100), 2)}x asphalt), peak slip {F(peak)} deg, grass {F(Grass(), 2)}",
                   asphaltStop100 > 0f && distance > 1.4f * asphaltStop100 && peak < 15f && Grass() > 0.99f);
        }

        /// <summary>Presses S on a virtual keyboard and counts game time until the physics sees full brake.</summary>
        IEnumerator BrakeDelay()
        {
            yield return Place(0f, -6f);
            yield return Cruise(100f);
            var settings = InputSystem.settings;
            var background = settings.backgroundBehavior;
            var editorBehaviour = settings.editorInputBehaviorInPlayMode;
            settings.backgroundBehavior = InputSettings.BackgroundBehavior.IgnoreFocus;
            settings.editorInputBehaviorInPlayMode = InputSettings.EditorInputBehaviorInPlayMode.AllDeviceInputAlwaysGoesToGameView;
            Keyboard keyboard = InputSystem.AddDevice<Keyboard>("RedlineTestKeyboard");
            try
            {
                input.ClearOverride();
                for (int i = 0; i < 30; i++) yield return null;   // adding a device can stall a frame
                float pressed = Time.time, delay = -1f, torqueAt = 0f;
                int pressedFrame = Time.frameCount;
                InputSystem.QueueStateEvent(keyboard, new KeyboardState(Key.S));
                while (Time.time - pressed < 1f)
                {
                    yield return null;
                    if (car.BrakeInput >= 0.99f) { delay = Time.time - pressed; break; }
                }
                int frames = Time.frameCount - pressedFrame;
                float frameMs = frames > 0 ? (Time.time - pressed) * 1000f / frames : 0f;
                WheelCollider front = car.GetComponentInChildren<WheelCollider>();
                torqueAt = front.brakeTorque;
                InputSystem.QueueStateEvent(keyboard, new KeyboardState());
                yield return null;
                Result("S key to full brake", "< 0.1 s", delay < 0f ? "not reached" : $"{F(delay * 1000f, 0)} ms ({frames} rendered frames at {F(frameMs, 0)} ms each, front torque {F(torqueAt, 0)} Nm)",
                       delay >= 0f && delay <= 0.1f);
            }
            finally
            {
                InputSystem.RemoveDevice(keyboard);
                settings.backgroundBehavior = background;
                settings.editorInputBehaviorInPlayMode = editorBehaviour;
            }
        }

        /// <summary>Emission brightness of the rear light surfaces as rendered (property block, else material).</summary>
        float RearLightLevel()
        {
            var block = new MaterialPropertyBlock();
            foreach (Renderer r in car.GetComponentsInChildren<Renderer>())
            {
                Material[] materials = r.sharedMaterials;
                for (int i = 0; i < materials.Length; i++)
                {
                    if (materials[i] == null || materials[i].name != "RL_Light_Rear") continue;
                    r.GetPropertyBlock(block, i);
                    Color c = block.isEmpty ? materials[i].GetColor("_EmissionColor") : block.GetColor("_EmissionColor");
                    return c.maxColorComponent;
                }
            }
            throw new Exception("no RL_Light_Rear surface on the car");
        }

        IEnumerator Hold(float seconds, float throttle, float brake)
        {
            for (float end = Time.time + seconds; Time.time < end;) { Drive(throttle, brake); yield return step; }
            yield return null;   // let LateUpdate catch up
        }

        IEnumerator BrakeLights()
        {
            yield return Place(0f, -6f);
            float rest = RearLightLevel();
            yield return Hold(3f, 1f, 0f);
            float driving = RearLightLevel();
            yield return Hold(0.4f, 0f, 1f);
            float braking = RearLightLevel();
            yield return Hold(0.4f, 0f, 0f);
            float released = RearLightLevel();
            bool dim = Mathf.Approximately(rest, released) && Mathf.Approximately(driving, released);

            // Reverse: sample every step, from the gear engaging until it is left again.
            yield return Place(0f, 100f);
            float dimmest = float.MaxValue;
            int samples = 0;
            float reverseKmh = 0f;
            // S to reverse, coast, stand still in reverse, then W as the brake.
            float[] throttles = { 0f, 0f, 0f, 1f }, brakes = { 1f, 0f, 0f, 0f };
            float[] seconds = { 3f, 1f, 4f, 0.2f };
            for (int phase = 0; phase < seconds.Length; phase++)
            {
                for (float end = Time.time + seconds[phase]; Time.time < end;)
                {
                    Drive(throttles[phase], brakes[phase]);
                    yield return step;
                    yield return null;
                    if (car.Gear >= 0) continue;
                    dimmest = Mathf.Min(dimmest, RearLightLevel());
                    reverseKmh = Mathf.Max(reverseKmh, -car.ForwardSpeed * 3.6f);
                    samples++;
                }
            }
            yield return Hold(4f, 1f, 0f);
            float forwardAgain = RearLightLevel();
            bool pass = dim && braking > 2f * released && samples > 20 && reverseKmh > 5f && Mathf.Approximately(dimmest, braking)
                        && car.Gear > 0 && Mathf.Approximately(forwardAgain, released);
            Result("Brake lights", "bright when braking and throughout reverse, dim otherwise",
                   $"rest {F(rest, 2)}, driving {F(driving, 2)}, braking {F(braking, 2)}, released {F(released, 2)}, " +
                   $"dimmest of {samples} samples in reverse {F(dimmest, 2)} (to {F(reverseKmh)} km/h), forward again {F(forwardAgain, 2)}", pass);
        }

        IEnumerator Steering()
        {
            foreach (float dir in new[] { 1f, -1f })
            {
                yield return Place(0f, 100f);
                yield return Cruise(100f);
                float maxSlip = 0f, maxYaw = 0f;
                for (float end = Time.time + 3f; Time.time < end;)
                {
                    Drive(0.5f, 0f, dir);
                    yield return step;
                    maxSlip = Mathf.Max(maxSlip, Mathf.Abs(FullSlip()));
                    maxYaw = Mathf.Max(maxYaw, Mathf.Abs(car.Body.angularVelocity.y));
                }
                Result($"Full steer {(dir > 0f ? "right" : "left")} at 100", "as before: ~11 deg slip, ~1.1 rad/s",
                       $"slip {F(maxSlip)} deg, yaw {F(maxYaw, 2)} rad/s", maxSlip < 15f && maxYaw > 0.9f && maxYaw < 1.3f);
            }
        }

        IEnumerator Reverse()
        {
            yield return Place(0f, 100f);
            for (float end = Time.time + 3.5f; Time.time < end;) { Drive(0f, 1f); yield return step; }
            float reverseKmh = -car.ForwardSpeed * 3.6f;
            int gear = car.Gear;
            for (float end = Time.time + 4f; Time.time < end;) { Drive(1f); yield return step; }
            Result("Reverse", "reverses <= 50 km/h, W brakes then drives", $"{F(reverseKmh)} km/h gear {gear}, then {F(car.ForwardSpeed * 3.6f)} km/h forward",
                   gear == -1 && reverseKmh > 20f && reverseKmh < 52f && car.ForwardSpeed > 5f);
        }

        IEnumerator Donut()
        {
            yield return Place(135f, 135f);
            int marks = skid.SectionsWritten;
            Vector3 start = car.Body.position;
            float yaw = car.transform.eulerAngles.y, turned = 0f, radius = 0f, maxKmh = 0f, nextPrint = 0f, t0 = Time.time;
            while (Time.time - t0 < 6f)
            {
                Drive(1f, 0f, 1f, true);
                yield return step;
                float now = car.transform.eulerAngles.y;
                turned += Mathf.DeltaAngle(yaw, now);
                yaw = now;
                Vector3 d = car.Body.position - start;
                radius = Mathf.Max(radius, new Vector2(d.x, d.z).magnitude);
                maxKmh = Mathf.Max(maxKmh, car.SpeedKmh);
                if (Time.time - t0 >= nextPrint)
                {
                    var rear = car.transform.Find("WheelColliders/WheelCollider_RL").GetComponent<WheelCollider>();
                    Log($"  t={F(Time.time - t0, 0)} turned {F(turned, 0)} deg, {F(car.SpeedKmh)} km/h, gear {car.Gear}, rear {F(rear.rpm, 0)} rpm, yaw {F(car.Body.angularVelocity.y, 2)} rad/s, donut {car.IsDonut}");
                    nextPrint += 1f;
                }
            }
            Result("Donut rotation (6 s)", ">= 360 deg", F(turned, 0) + " deg", turned >= 360f);
            Result("Donut radius", "<= 8 m", F(radius, 2) + $" m (max {F(maxKmh)} km/h)", radius <= 8f);
            Result("Donut tyre marks", "> 0", (skid.SectionsWritten - marks) + " sections", skid.SectionsWritten > marks);
        }

        IEnumerator HandbrakeTap()
        {
            yield return Place(0f, 100f);
            yield return Cruise(70f);
            float peak = 0f, turned = 0f, yaw = car.transform.eulerAngles.y, t0 = Time.time;
            while (Time.time - t0 < 4f)
            {
                bool tap = Time.time - t0 < 0.4f;
                Drive(1f, 0f, tap ? 1f : 0f, tap);
                yield return step;
                peak = Mathf.Max(peak, Mathf.Abs(FullSlip()));
                float now = car.transform.eulerAngles.y;
                turned += Mathf.DeltaAngle(yaw, now);
                yaw = now;
            }
            Result("Handbrake tap 0.4 s at 70", "peak 20-50 deg, no spin", $"peak {F(peak)} deg, turned {F(turned, 0)} deg, end slip {F(FullSlip())} deg",
                   peak >= 20f && peak <= 50f);   // no spin = never near 90 deg; heading keeps changing in a held drift
        }

        /// <summary>Initiates a right-hand drift with a short handbrake pull.</summary>
        IEnumerator StartDrift()
        {
            yield return Place(105f, 80f);
            yield return Cruise(60f);
            for (float end = Time.time + 0.4f; Time.time < end;) { Drive(1f, 0f, 1f, true); yield return step; }
        }

        IEnumerator HeldDrift()
        {
            int marks = skid.SectionsWritten;
            yield return StartDrift();
            float held = 0f, longest = 0f, peak = 0f, nextPrint = 0f, t0 = Time.time;
            while (Time.time - t0 < 9f)
            {
                // Right-hand drift: velocity is left of the nose. Steer in when shallow, countersteer when deep.
                float slip = -FullSlip();
                float steer = Mathf.Clamp((32f - slip) / 12f, -1f, 1f);
                Drive(1f, 0f, steer);
                yield return step;
                peak = Mathf.Max(peak, Mathf.Abs(slip));
                held = slip >= 20f && slip <= 45f ? held + Time.fixedDeltaTime : 0f;
                longest = Mathf.Max(longest, held);
                if (Time.time - t0 >= nextPrint)
                {
                    Log($"  t={F(Time.time - t0, 0)} slip {F(slip)} steer {F(steer, 2)} {F(car.SpeedKmh)} km/h holding {car.IsHoldingDrift}");
                    nextPrint += 1f;
                }
            }
            Result("Held drift 20-45 deg", ">= 4 s", $"{F(longest, 2)} s (peak {F(peak)} deg)", longest >= 4f);
            Result("Drift tyre marks", "> 0", (skid.SectionsWritten - marks) + " sections", skid.SectionsWritten > marks);

            // Countersteering must straighten an established drift.
            yield return StartDrift();
            for (float end = Time.time + 2f; Time.time < end;) { Drive(1f, 0f, Mathf.Clamp((32f + FullSlip()) / 12f, -1f, 1f)); yield return step; }
            float before = Mathf.Abs(FullSlip());
            for (float end = Time.time + 2f; Time.time < end;) { Drive(0.7f, 0f, -0.6f); yield return step; }
            float after = Mathf.Abs(FullSlip());
            Result("Countersteer straightens", "< 15 deg after 2 s", $"{F(before)} -> {F(after)} deg", after < 15f);
        }

        IEnumerator FullLock()
        {
            yield return Place(0f, 100f);
            yield return Cruise(70f);
            float peak = 0f, turned = 0f, yaw = car.transform.eulerAngles.y, t0 = Time.time;
            while (Time.time - t0 < 4f)
            {
                bool pull = Time.time - t0 < 2f;
                Drive(1f, 0f, pull ? 1f : 0f, pull);
                yield return step;
                peak = Mathf.Max(peak, Mathf.Abs(FullSlip()));
                float now = car.transform.eulerAngles.y;
                turned += Mathf.DeltaAngle(yaw, now);
                yaw = now;
            }
            Result("Handbrake + full lock 2 s", "may spin", $"peak {F(peak)} deg, turned {F(turned, 0)} deg", true);
        }

        IEnumerator LockedTurn()
        {
            yield return Place(0f, 100f);
            yield return Cruise(70f);
            float peak = 0f, turned = 0f, yaw = car.transform.eulerAngles.y, t0 = Time.time;
            while (Time.time - t0 < 4f)
            {
                bool pull = Time.time - t0 < 1f;
                Drive(0f, 0f, pull ? 1f : 0f, pull);
                yield return step;
                peak = Mathf.Max(peak, Mathf.Abs(FullSlip()));
                float now = car.transform.eulerAngles.y;
                turned += Mathf.DeltaAngle(yaw, now);
                yaw = now;
            }
            Result("Space only, 1 s at 70", "as before: locked turn, ~90 deg slip", $"peak {F(peak)} deg, turned {F(turned, 0)} deg", peak > 45f);
        }

        IEnumerator Gentle()
        {
            yield return Place(0f, 0f);
            int marks = skid.SectionsWritten;
            float t0 = Time.time;
            while (Time.time - t0 < 14f)
            {
                float t = Time.time - t0;
                Drive(car.SpeedKmh < 50f && t < 11f ? 0.35f : 0f, t >= 11f && car.SpeedKmh > 8f ? 0.2f : 0f,
                      t > 4f && t < 11f ? 0.2f * Mathf.Sin(t * 1.5f) : 0f);
                Wrap();
                yield return step;
            }
            Result("Gentle driving tyre marks", "none", (skid.SectionsWritten - marks) + " sections", skid.SectionsWritten == marks);
        }

        IEnumerator ResetTest()
        {
            yield return Place(0f, 40f);
            car.Teleport(new Vector3(0f, 1.3f, 40f), Quaternion.Euler(0f, 0f, 150f));
            yield return Wait(1.5f);
            float before = car.transform.up.y;
            car.ResetVehicle();
            yield return Wait(3f);
            Result("Reset", "upright and still", $"up.y {F(before, 2)} -> {F(car.transform.up.y, 2)}, speed {F(car.Speed, 3)} m/s",
                   before < 0.5f && car.transform.up.y > 0.99f && car.Speed < 0.1f);
        }

        IEnumerator CameraSwitch()
        {
            yield return Place(0f, -6f);
            var settings = InputSystem.settings;
            var background = settings.backgroundBehavior;
            var editorBehaviour = settings.editorInputBehaviorInPlayMode;
            settings.backgroundBehavior = InputSettings.BackgroundBehavior.IgnoreFocus;
            settings.editorInputBehaviorInPlayMode = InputSettings.EditorInputBehaviorInPlayMode.AllDeviceInputAlwaysGoesToGameView;
            Keyboard keyboard = InputSystem.AddDevice<Keyboard>("RedlineTestKeyboard");
            try
            {
                var seen = new StringBuilder(cam.CurrentView.ToString());
                for (int press = 0; press < 2; press++)
                {
                    InputSystem.QueueStateEvent(keyboard, new KeyboardState(Key.C));
                    yield return null;
                    yield return null;
                    InputSystem.QueueStateEvent(keyboard, new KeyboardState());
                    yield return null;
                    yield return null;
                    seen.Append(" > ").Append(cam.CurrentView);
                }
                Result("Camera switch (C key)", "Chase > Cockpit > Chase", seen.ToString(), seen.ToString() == "Chase > Cockpit > Chase");
            }
            finally
            {
                InputSystem.RemoveDevice(keyboard);
                settings.backgroundBehavior = background;
                settings.editorInputBehaviorInPlayMode = editorBehaviour;
            }
        }

        IEnumerator SpeedCamera()
        {
            yield return Place(0f, -6f);
            Camera lens = cam.GetComponent<Camera>();
            yield return null;
            float restFov = lens.fieldOfView;
            Time.timeScale = FastTimeScale;
            while (car.SpeedKmh < 250f) { Drive(1f); Wrap(); yield return step; }
            Time.timeScale = 1f;
            for (float end = Time.time + 1f; Time.time < end;) { Drive(1f); Wrap(); yield return null; }
            float chase = lens.fieldOfView, blur = cam.MotionBlurAmount, kmh = car.SpeedKmh;
            cam.ToggleView();
            for (float end = Time.time + 0.5f; Time.time < end;) { Drive(1f); Wrap(); yield return null; }
            float cockpit = lens.fieldOfView;
            cam.ToggleView();
            Result("Speed FOV and blur", "chase 60->88, cockpit 65->78, blur rises",
                   $"rest {F(restFov)}, chase {F(chase)} and blur {F(blur, 2)} at {F(kmh, 0)} km/h, cockpit {F(cockpit)}",
                   Mathf.Abs(restFov - 60f) < 1f && chase > 75f && cockpit > 72f && blur > 0.1f);
        }

        IEnumerator Listeners()
        {
            int total = 0, active = 0;
            foreach (GameObject root in gameObject.scene.GetRootGameObjects())
                foreach (AudioListener listener in root.GetComponentsInChildren<AudioListener>(true))
                {
                    total++;
                    if (listener.isActiveAndEnabled) active++;
                }
            Result("AudioListeners", "exactly 1", $"{active} active, {total} in scene", total == 1 && active == 1);
            yield return null;
        }

        // ---------------------------------------------------------------- audio tests

        VehicleAudio Sound => car.GetComponent<VehicleAudio>();

        static float ClipRms(AudioClip clip, out float peak)
        {
            var data = new float[clip.samples * clip.channels];
            clip.GetData(data, 0);
            double sum = 0; peak = 0f;
            foreach (float s in data) { sum += s * s; peak = Mathf.Max(peak, Mathf.Abs(s)); }
            return Mathf.Sqrt((float)(sum / data.Length));
        }

        IEnumerator AudioImports()
        {
            var wrong = new StringBuilder();
            string[] guids = AssetDatabase.FindAssets("t:AudioClip", new[] { "Assets/Audio/Vehicles" });
            foreach (string guid in guids)
            {
                string path = AssetDatabase.GUIDToAssetPath(guid), name = Path.GetFileNameWithoutExtension(path);
                var importer = (AudioImporter)AssetImporter.GetAtPath(path);
                var clip = AssetDatabase.LoadAssetAtPath<AudioClip>(path);
                AudioImporterSampleSettings s = importer.defaultSampleSettings;
                bool format = name.StartsWith("engine_") ? s.compressionFormat == AudioCompressionFormat.PCM
                    : s.compressionFormat == AudioCompressionFormat.Vorbis || s.compressionFormat == AudioCompressionFormat.ADPCM;
                float rms = ClipRms(clip, out float peak);
                Log($"  {name}: ch {clip.channels}, {clip.frequency} Hz, {F(clip.length, 3)} s, {s.loadType} {s.compressionFormat}, peak {F(peak, 3)}, rms {F(rms, 3)}");
                if (clip.channels != 1 || s.loadType != AudioClipLoadType.DecompressOnLoad || !format) wrong.Append(' ').Append(name);
            }
            Result("Audio import settings", "22 clips mono, Decompress On Load, engine PCM",
                   $"{guids.Length} clips, wrong:{(wrong.Length == 0 ? " none" : wrong.ToString())}", guids.Length == 22 && wrong.Length == 0);
            yield return null;
        }

        /// <summary>Reads the engine AudioSources: the audible layers must bracket the RPM and be pitched to it.</summary>
        void CheckLayers(string label, float expectedRpm)
        {
            VehicleAudio sound = Sound;
            var active = new StringBuilder();
            float rpm = sound.SmoothedRpm, worstPitch = 0f, power = 0f;
            bool bracket = true;
            int count = 0;
            for (int i = 0; i < sound.LayerCount; i++)
            {
                AudioSource on = sound.EngineOnSource(i), off = sound.EngineOffSource(i);
                if (on.volume <= 0f && off.volume <= 0f) continue;
                count++;
                power += on.volume * on.volume + off.volume * off.volume;
                worstPitch = Mathf.Max(worstPitch, Mathf.Abs(on.pitch - rpm / sound.LayerRpm(i)), Mathf.Abs(off.pitch - rpm / sound.LayerRpm(i)));
                // Audible layers must be the neighbours of this RPM.
                float below = i > 0 ? sound.LayerRpm(i - 1) : 0f;
                float above = i < sound.LayerCount - 1 ? sound.LayerRpm(i + 1) : float.MaxValue;
                if (rpm < below || rpm > above) bracket = false;
                active.Append($" {F(sound.LayerRpm(i), 0)}(pitch {F(on.pitch, 3)}, on {F(on.volume, 2)}, off {F(off.volume, 2)}, playing {on.isPlaying && off.isPlaying})");
                if (!on.isPlaying || !off.isPlaying) bracket = false;
            }
            Result($"Engine layers at {label}", $"neighbouring layers of {F(expectedRpm, 0)} rpm, pitch = rpm / layer",
                   $"rpm {F(rpm, 0)}:{active}, combined gain {F(Mathf.Sqrt(power), 3)}",
                   bracket && count >= 1 && count <= 2 && worstPitch < 0.001f && Mathf.Abs(rpm - expectedRpm) < 30f);
        }

        IEnumerator EngineLayers()
        {
            yield return Place(0f, -6f);
            yield return Wait(1f);
            CheckLayers("idle", car.Config.idleRpm);
            foreach (float rpm in new[] { 3000f, 6000f, 8000f })
            {
                Sound.TestRpm = rpm;
                yield return Wait(0.6f);
                yield return null;
                CheckLayers(F(rpm, 0), rpm);
            }
            Sound.TestRpm = 0f;
        }

        IEnumerator ShiftAndPops()
        {
            yield return Place(0f, -6f);
            VehicleAudio sound = Sound;
            int shifts = sound.ShiftsPlayed, gearUps = 0, lastGear = car.Gear;
            float worstLag = 0f, lagSum = 0f;
            int samples = 0;
            // A fixed 60 fps of game time: the lag must not depend on how fast the Editor happens to render.
            Time.captureFramerate = 60;
            while (car.SpeedKmh < 150f || car.Rpm < 6500f)
            {
                Drive(1f);
                yield return step;
                yield return null;
                if (car.Gear > lastGear) gearUps++;
                lastGear = car.Gear;
                float lag = Mathf.Abs(sound.SmoothedRpm - car.Rpm);
                worstLag = Mathf.Max(worstLag, lag);
                lagSum += lag; samples++;
                Wrap();
            }
            Time.captureFramerate = 0;
            Result("Audio rpm follows the car (60 fps)", "mean error < 250 rpm", $"mean {F(lagSum / samples, 0)} rpm, worst {F(worstLag, 0)} rpm (at gear changes)",
                   lagSum / samples < 250f);
            Result("Gear shift sound", "one per upshift", $"{sound.ShiftsPlayed - shifts} sounds, {gearUps} upshifts",
                   gearUps > 0 && sound.ShiftsPlayed - shifts == gearUps);

            float liftRpm = car.Rpm;
            int before = sound.PopsPlayed;
            yield return Hold(2f, 0f, 0f);
            int pops = sound.PopsPlayed - before;
            Result("Lift-off pops", "2-6 pops above 5500 rpm", $"{pops} pops after lifting at {F(liftRpm, 0)} rpm", liftRpm > 5500f && pops >= 2 && pops <= 6);
        }

        float squealMax;   // loudest squeal source volume seen by ListenSqueal
        float limiterLow, limiterHigh;   // engine gain range seen while on the rev limiter

        float EngineGain()
        {
            float power = 0f;
            for (int i = 0; i < Sound.LayerCount; i++)
            {
                float on = Sound.EngineOnSource(i).volume, off = Sound.EngineOffSource(i).volume;
                power += on * on + off * off;
            }
            return Mathf.Sqrt(power);
        }

        IEnumerator ListenSqueal(float seconds, Func<float, (float throttle, float brake, float steer, bool handbrake)> drive)
        {
            squealMax = 0f;
            for (float t0 = Time.time; Time.time - t0 < seconds;)
            {
                var d = drive(Time.time - t0);
                Drive(d.throttle, d.brake, d.steer, d.handbrake);
                yield return step;
                yield return null;
                squealMax = Mathf.Max(squealMax, Sound.Squeal.volume);
                if (car.Rpm >= car.Config.limiterRpm - 50f && !car.IsAbsActive)
                {
                    float gain = EngineGain();
                    limiterLow = Mathf.Min(limiterLow, gain);
                    limiterHigh = Mathf.Max(limiterHigh, gain);
                }
                Wrap();
            }
        }

        IEnumerator SquealNormal()
        {
            yield return Place(0f, 0f);
            yield return ListenSqueal(14f, t => (car.SpeedKmh < 50f && t < 11f ? 0.35f : 0f, t >= 11f && car.SpeedKmh > 8f ? 0.2f : 0f,
                                                 t > 4f && t < 11f ? 0.2f * Mathf.Sin(t * 1.5f) : 0f, false));
            Result("Squeal in normal driving", "silent", "max volume " + F(squealMax, 3), squealMax <= 0f);
        }

        IEnumerator SquealDonut()
        {
            yield return Place(135f, 135f);
            limiterLow = float.MaxValue; limiterHigh = 0f;
            yield return ListenSqueal(5f, t => (1f, 0f, 1f, true));
            Result("Rev limiter flutter (donut)", "engine gain swings > 0.15",
                   limiterHigh > 0f ? $"gain {F(limiterLow, 2)}-{F(limiterHigh, 2)}" : "limiter not reached", limiterHigh - limiterLow > 0.15f);
            Result("Squeal in the donut", "audible (> 0.15)", $"max volume {F(squealMax, 3)}, engine rpm {F(Sound.SmoothedRpm, 0)} at {F(car.SpeedKmh)} km/h",
                   squealMax > 0.15f);
            yield return ListenSqueal(1.5f, t => (0f, 1f, 0f, false));
            yield return ListenSqueal(0.3f, t => (0f, 0f, 0f, false));
            Result("Squeal stops after the donut", "silent", "volume " + F(Sound.Squeal.volume, 3), Sound.Squeal.volume <= 0f);
        }

        IEnumerator SquealDrift()
        {
            yield return StartDrift();
            yield return ListenSqueal(5f, t => (1f, 0f, Mathf.Clamp((32f + FullSlip()) / 12f, -1f, 1f), false));
            Result("Squeal in a held drift", "audible (> 0.15)", $"max volume {F(squealMax, 3)}, holding {car.IsHoldingDrift}", squealMax > 0.15f);
        }

        IEnumerator SquealGrass()
        {
            SetGround(SurfaceType.Grass);
            yield return Place(-300f, 100f);
            yield return ListenSqueal(5f, t => (1f, 0f, 1f, true));
            float volume = squealMax, grassLoop = Sound.Grass.volume, roadLoop = Sound.Road.volume;
            Result("Squeal on grass (donut)", "silent", $"max volume {F(volume, 3)}, grass {F(Grass(), 2)}", volume <= 0f && Grass() > 0.99f);
            Result("Grass loop replaces road noise", "grass > 0, road 0", $"grass {F(grassLoop, 3)}, road {F(roadLoop, 3)}", grassLoop > 0f && roadLoop <= 0.001f);
        }

        /// <summary>Loudness of the engine as mixed: clip RMS times source volume, summed by power.</summary>
        float EngineRms()
        {
            double sum = 0;
            for (int i = 0; i < Sound.LayerCount; i++)
                foreach (AudioSource s in new[] { Sound.EngineOnSource(i), Sound.EngineOffSource(i) })
                    if (s.volume > 0f) { float v = s.volume * ClipRms(s.clip, out _); sum += v * v; }
            return Mathf.Sqrt((float)sum);
        }

        IEnumerator WindAndCockpit()
        {
            SetGround(SurfaceType.Asphalt);
            yield return Place(0f, -6f);
            float[] speeds = { 60f, 120f, 200f, 280f };
            var volumes = new float[speeds.Length];
            var line = new StringBuilder();
            bool engineAbove = true;
            int next = 0;
            Time.timeScale = FastTimeScale;
            for (float end = Time.time + 40f; next < speeds.Length && Time.time < end;)
            {
                Drive(1f);
                yield return step;
                Wrap();
                if (car.SpeedKmh < speeds[next]) continue;
                yield return null;
                volumes[next] = Sound.Wind.volume;
                float windRms = Sound.Wind.volume * ClipRms(Sound.Wind.clip, out _), engineRms = EngineRms();
                line.Append($" {F(speeds[next], 0)}: wind {F(volumes[next], 3)} (rms {F(windRms, 3)}, engine rms {F(engineRms, 3)})");
                if (windRms >= engineRms) engineAbove = false;
                next++;
            }
            Time.timeScale = 1f;
            bool rising = next == speeds.Length && volumes[0] < volumes[1] && volumes[1] < volumes[2] && volumes[2] < volumes[3];
            Result("Wind rises with speed", "rises 60 < 120 < 200 < 280 km/h", line.ToString().Trim(), rising);
            Result("Wind stays below the engine", "wind rms < engine rms (clip rms x volume)", engineAbove ? "below at all 4 speeds" : "above, see wind row", engineAbove);

            yield return Place(0f, -6f);
            Sound.TestRpm = 5000f;
            yield return Hold(0.6f, 0f, 0f);
            bool chaseOff = !AnyMuffle();
            cam.ToggleView();
            yield return Hold(0.5f, 0f, 0f);
            bool cockpitOn = AllMuffle();
            float cutoff = Sound.Muffle[0].cutoffFrequency;
            cam.ToggleView();
            yield return Hold(0.5f, 0f, 0f);
            bool offAgain = !AnyMuffle();
            Sound.TestRpm = 0f;
            Result("Cockpit low-pass filter", "off in chase, on in cockpit, off again",
                   $"chase off {chaseOff}, cockpit on {cockpitOn} at {F(cutoff, 0)} Hz ({Sound.Muffle.Length} filters), off again {offAgain}",
                   chaseOff && cockpitOn && offAgain);
        }

        bool AnyMuffle() { foreach (AudioLowPassFilter f in Sound.Muffle) if (f.enabled) return true; return false; }
        bool AllMuffle() { foreach (AudioLowPassFilter f in Sound.Muffle) if (!f.enabled) return false; return true; }

        readonly float[] outputBuffer = new float[8192];
        float outputPeak;

        void SampleOutput()
        {
            for (int channel = 0; channel < 2; channel++)
            {
                AudioListener.GetOutputData(outputBuffer, channel);
                foreach (float s in outputBuffer) outputPeak = Mathf.Max(outputPeak, Mathf.Abs(s));
            }
        }

        /// <summary>Real time (no fast-forward), sampling the AudioListener every rendered frame.</summary>
        IEnumerator Measure(string name, float seconds, Func<float, (float throttle, float brake, float steer, bool handbrake)> drive)
        {
            outputPeak = 0f;
            float longestFrame = 0f;
            for (float t0 = Time.time; Time.time - t0 < seconds;)
            {
                var d = drive(Time.time - t0);
                Drive(d.throttle, d.brake, d.steer, d.handbrake);
                yield return null;
                longestFrame = Mathf.Max(longestFrame, Time.unscaledDeltaTime);
                SampleOutput();
                Wrap();
            }
            string measured = $"peak {F(outputPeak, 3)} at {F(car.SpeedKmh, 0)} km/h, longest frame {F(longestFrame * 1000f, 0)} ms";
            if (outputPeak < 0.01f) { rows.Add($"{name} | < 1.0 | NOT TESTED (no audio output: {measured}) | -"); Log("  " + name + ": no output"); }
            else Result(name, "< 1.0", measured, outputPeak < 1f);
        }

        IEnumerator OutputPeak()
        {
            if (EditorUtility.audioMasterMute) throw new Exception("the Editor has audio muted");
            yield return Place(0f, -6f);
            yield return Measure("Output peak, full throttle (chase)", 18f, t => (1f, 0f, 0f, false));
            yield return Measure("Output peak, lift-off and braking (chase)", 4f, t => (0f, t > 1.5f ? 1f : 0f, 0f, false));
            yield return Place(135f, 135f);
            yield return Measure("Output peak, donut (chase)", 6f, t => (1f, 0f, 1f, true));
            yield return Place(135f, 135f);
            cam.ToggleView();
            yield return Measure("Output peak, donut (cockpit)", 6f, t => (1f, 0f, 1f, true));
            cam.ToggleView();
        }
    }
}
#endif

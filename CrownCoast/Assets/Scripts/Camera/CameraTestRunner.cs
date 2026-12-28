#if UNITY_EDITOR
using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using Redline.Events;
using UnityEditor;
using UnityEngine;

namespace Redline.Vehicle
{
    /// <summary>
    /// Editor-only chase camera check, started from REDLINE/Run Camera Tests: a Crown Loop lap, Valley Road, a donut
    /// and 60 s of standing still. Measures every rendered frame and writes ../SourceAssets/Exports/camera_tests.txt.
    /// </summary>
    public class CameraTestRunner : MonoBehaviour
    {
        const float WheelBase = 2.7f;
        const float DriveTimeScale = 2f;

        class Stats
        {
            public string name;
            public int frames, lowFrames, highRoofFrames, pulledFrames;
            public float minHeight = float.MaxValue, minGround = float.MaxValue, maxRoof = float.MinValue;
            public string atMinHeight = "", atMinGround = "", atMaxRoof = "";
            public readonly Dictionary<string, int> obstacles = new Dictionary<string, int>();
        }

        VehicleController car;
        VehicleCamera follow;
        VehicleInput input;
        RoadMap map;
        Camera cam;
        StreamWriter file;
        string exports;
        Stats stats;
        readonly List<Stats> all = new List<Stats>();
        readonly List<Vector3> roof = new List<Vector3>();   // car space
        readonly RaycastHit[] hits = new RaycastHit[16];
        float nextSample;
        int errors;

        public void Begin(VehicleController vehicle, VehicleCamera camera, RoadMap roads)
        {
            car = vehicle;
            follow = camera;
            map = roads;
            input = car.GetComponent<VehicleInput>();
            cam = camera.GetComponent<Camera>();
            exports = Path.GetFullPath(Path.Combine(Application.dataPath, "../../SourceAssets/Exports"));
            Directory.CreateDirectory(exports);
            file = new StreamWriter(Path.Combine(exports, "camera_tests.txt")) { AutoFlush = true };
            Application.runInBackground = true;
            Application.logMessageReceived += CountErrors;
            FindRoof();
            StartCoroutine(RunAll());
        }

        void OnDestroy()
        {
            Application.logMessageReceived -= CountErrors;
            Time.timeScale = 1f;
            if (input != null) input.ClearOverride();
            file?.Dispose();
        }

        void CountErrors(string message, string stack, LogType type)
        {
            if (type != LogType.Error && type != LogType.Exception && type != LogType.Assert) return;
            errors++;
            file?.WriteLine("  CONSOLE " + type + ": " + message);
        }

        void Log(string line) => file.WriteLine(line);
        static string F(float v, int decimals = 2) => v.ToString("F" + decimals, CultureInfo.InvariantCulture);

        /// <summary>The highest 6 cm of the bodywork: what has to stay below the middle of the screen.</summary>
        void FindRoof()
        {
            var points = new List<Vector3>();
            float top = 0f;
            foreach (MeshFilter filter in car.GetComponentsInChildren<MeshFilter>())
            {
                if (filter.sharedMesh == null) continue;
                Matrix4x4 toCar = car.transform.worldToLocalMatrix * filter.transform.localToWorldMatrix;
                foreach (Vector3 v in filter.sharedMesh.vertices)
                {
                    Vector3 p = toCar.MultiplyPoint3x4(v);
                    top = Mathf.Max(top, p.y);
                    points.Add(p);
                }
            }
            var cells = new HashSet<Vector2Int>();
            foreach (Vector3 p in points)
                if (p.y > top - 0.06f && cells.Add(new Vector2Int(Mathf.RoundToInt(p.x * 10f), Mathf.RoundToInt(p.z * 10f))))
                    roof.Add(p);
            float back = float.MaxValue, front = float.MinValue;
            foreach (Vector3 p in roof) { back = Mathf.Min(back, p.z); front = Mathf.Max(front, p.z); }
            Log($"roof: {roof.Count} points, highest {F(top)} m above the car origin, from z {F(back)} to {F(front)}");
        }

        IEnumerator RunAll()
        {
            yield return null;
            Time.timeScale = 1f;
            Vector3 home = car.transform.position;
            Quaternion homeRotation = car.transform.rotation;

            Section("Start");
            input.SetOverride(0f, 0f, 0f, false);
            yield return Watch(3f);
            yield return Shot("play_camera_start.png");

            Time.timeScale = DriveTimeScale;
            yield return Guard(DriveRoad("Crown Loop", map.Loop.points, true));
            RoadMap.Road valley = Array.Find(map.roads, r => r.name == "Valley Road");
            yield return Guard(DriveRoad("Valley Road", valley.points, valley.closed));

            Time.timeScale = 1f;
            Section("Donut");
            car.Teleport(home + Vector3.up * 0.05f, homeRotation);
            input.SetOverride(0f, 0f, 0f, false);
            yield return Watch(1f);
            input.SetOverride(1f, 0f, 1f, true);
            yield return Watch(12f);
            input.SetOverride(0f, 1f, 0f, true);
            yield return Watch(3f);

            Section("Standing still 60 s");
            input.SetOverride(0f, 0f, 0f, true);
            yield return Watch(60f);
            Log($"  end: height {F(Height())} m, {F(Behind())} m behind, fov {F(cam.fieldOfView, 1)}, pulled in {F(1f - follow.CollisionFraction)}");
            yield return Shot("play_camera_after.png");

            Section("Trigger behind the car");
            var box = new GameObject("TestTrigger", typeof(BoxCollider));
            box.transform.SetPositionAndRotation(car.transform.position - car.transform.forward * 3f + Vector3.up * 1.8f, car.transform.rotation);
            box.GetComponent<BoxCollider>().size = new Vector3(6f, 3f, 0.3f);
            box.GetComponent<BoxCollider>().isTrigger = true;
            yield return Watch(1f);
            Log($"  with trigger: {F(Behind())} m behind, height {F(Height())} m");
            Destroy(box);

            Section("Wall behind the car");
            var wall = new GameObject("TestWall", typeof(BoxCollider));
            wall.transform.SetPositionAndRotation(car.transform.position - car.transform.forward * 3.5f + Vector3.up * 1.5f, car.transform.rotation);
            wall.GetComponent<BoxCollider>().size = new Vector3(6f, 3f, 0.3f);
            yield return Watch(1f);
            Log($"  with wall: {F(Behind())} m behind, height {F(Height())} m");
            Destroy(wall);
            yield return Watch(3f);
            Log($"  3 s after removing it: {F(Behind())} m behind, height {F(Height())} m, pulled in {F(1f - follow.CollisionFraction, 3)}");

            Log("== SUMMARY (section | frames | min height above car | min above ground | max roof viewport y) ==");
            foreach (Stats s in all)
            {
                Log($"{s.name} | {s.frames} | {F(s.minHeight)} m | {F(s.minGround)} m | {F(s.maxRoof, 3)}");
                Log($"  min height at {s.atMinHeight}");
                Log($"  min ground at {s.atMinGround}");
                Log($"  max roof at {s.atMaxRoof}");
                Log($"  frames below 1.9 m: {s.lowFrames}, roof above middle: {s.highRoofFrames}, pulled in: {s.pulledFrames}");
                foreach (var o in s.obstacles) Log($"  obstacle {o.Key}: {o.Value} frames");
            }
            Log("Console errors during run: " + errors);
            Log("RUN COMPLETE");
            EditorApplication.isPlaying = false;
        }

        IEnumerator Guard(IEnumerator test)
        {
            while (true)
            {
                object current;
                try
                {
                    if (!test.MoveNext()) yield break;
                    current = test.Current;
                }
                catch (Exception e) { Log("  NOT TESTED: " + e.Message); yield break; }
                yield return current;
            }
        }

        void Section(string name)
        {
            stats = new Stats { name = name };
            all.Add(stats);
            Log("== " + name + " ==");
        }

        float Height() => cam.transform.position.y - car.transform.position.y;

        float Behind()
        {
            Vector3 d = car.transform.position - cam.transform.position;
            return new Vector2(d.x, d.z).magnitude;
        }

        IEnumerator Watch(float seconds)
        {
            var end = new WaitForEndOfFrame();
            for (float until = Time.time + seconds; Time.time < until;)
            {
                yield return end;
                Measure();
            }
        }

        /// <summary>Called after the camera's LateUpdate.</summary>
        void Measure()
        {
            Transform c = car.transform, v = cam.transform;
            float height = Height();
            float ground = float.NaN;
            int count = Physics.RaycastNonAlloc(v.position + Vector3.up * 1.5f, Vector3.down, hits, 60f, ~0, QueryTriggerInteraction.Ignore);
            float nearest = float.MaxValue;
            for (int i = 0; i < count; i++)
                if (hits[i].collider.attachedRigidbody != car.Body && hits[i].distance < nearest) nearest = hits[i].distance;
            if (nearest < float.MaxValue) ground = nearest - 1.5f;
            float roofY = float.MinValue;
            foreach (Vector3 p in roof)
            {
                Vector3 view = cam.WorldToViewportPoint(c.TransformPoint(p));
                if (view.z > 0f) roofY = Mathf.Max(roofY, view.y);
            }
            string what = follow.Obstacle != null ? follow.Obstacle.name : "-";
            string state = $"{F(car.SpeedKmh, 0)} km/h, pos {c.position.ToString("F0")}, car pitch {F(Mathf.Asin(c.forward.y) * Mathf.Rad2Deg, 1)} deg, "
                           + $"out {F(follow.CollisionFraction)}, obstacle {what}, height {F(height)}";

            stats.frames++;
            if (height < stats.minHeight) { stats.minHeight = height; stats.atMinHeight = state; }
            if (ground < stats.minGround) { stats.minGround = ground; stats.atMinGround = state; }
            if (roofY > stats.maxRoof) { stats.maxRoof = roofY; stats.atMaxRoof = state; }
            if (height < 1.9f) stats.lowFrames++;
            if (roofY > 0.5f) stats.highRoofFrames++;
            if (follow.CollisionFraction < 0.98f)
            {
                stats.pulledFrames++;
                stats.obstacles.TryGetValue(what, out int n);
                stats.obstacles[what] = n + 1;
            }
            if (Time.time >= nextSample)
            {
                nextSample = Time.time + 2f;
                Log($"  {state}, ground {F(ground)}, roof {F(roofY, 3)}");
            }
        }

        IEnumerator Shot(string name)
        {
            yield return new WaitForEndOfFrame();
            Texture2D texture = ScreenCapture.CaptureScreenshotAsTexture();
            File.WriteAllBytes(Path.Combine(exports, name), texture.EncodeToPNG());
            Destroy(texture);
        }

        // ---------------------------------------------------------------- driving

        IEnumerator DriveRoad(string name, Vector3[] points, bool closed)
        {
            Section(name);
            var d = new float[points.Length + (closed ? 1 : 0)];
            for (int i = 1; i < d.Length; i++)
            {
                Vector3 step = points[i % points.Length] - points[i - 1];
                d[i] = d[i - 1] + new Vector2(step.x, step.z).magnitude;
            }
            float length = d[d.Length - 1];

            Vector3 At(float s)
            {
                s = closed ? Mathf.Repeat(s, length) : Mathf.Clamp(s, 0f, length);
                int i = Array.BinarySearch(d, s);
                if (i < 0) i = ~i - 1;
                i = Mathf.Clamp(i, 0, d.Length - 2);
                return Vector3.Lerp(points[i], points[(i + 1) % points.Length], Mathf.InverseLerp(d[i], d[i + 1], s));
            }

            Vector3 Way(float s) => Vector3.ProjectOnPlane(At(s + 3f) - At(s - 3f), Vector3.up).normalized;

            // Cornering at 7 m/s2, braking at 7 m/s2 before slow parts.
            const float ds = 4f, grip = 7f, top = 62f;
            var limit = new float[Mathf.CeilToInt(length / ds)];
            for (int i = 0; i < limit.Length; i++)
            {
                float turn = Mathf.Abs(Vector3.SignedAngle(Way(i * ds - 6f), Way(i * ds + 6f), Vector3.up)) * Mathf.Deg2Rad;
                limit[i] = turn < 0.002f || float.IsNaN(turn) ? top : Mathf.Min(top, Mathf.Sqrt(grip * 12f / turn));
            }
            for (int pass = 0; pass < 2; pass++)
                for (int i = limit.Length - 1; i >= 0; i--)
                {
                    float after = limit[closed ? (i + 1) % limit.Length : Mathf.Min(i + 1, limit.Length - 1)];
                    limit[i] = Mathf.Min(limit[i], Mathf.Sqrt(after * after + 2f * grip * ds));
                }
            if (!closed)
                for (int i = 0; i < limit.Length; i++) limit[i] = Mathf.Min(limit[i], Mathf.Sqrt(Mathf.Max(0f, length - 10f - i * ds) * 2f * grip) + 3f);

            float s0 = closed ? 0f : 6f;
            car.Teleport(At(s0) + Vector3.up * 0.05f, Quaternion.LookRotation(Way(s0)));
            input.SetOverride(0f, 0f, 0f, false);
            yield return Watch(1f);

            float at = s0, gone = 0f, stuck = 0f, goal = closed ? length : length - 20f - s0;
            bool fast = false, uphill = false;
            var end = new WaitForEndOfFrame();
            var physics = new WaitForFixedUpdate();
            float lastPhysics = Time.fixedTime;
            while (gone < goal)
            {
                // Steer once per physics step, measure once per rendered frame.
                yield return physics;
                float now = at;
                float best = float.MaxValue;
                for (float s = at - 12f; s <= at + 12f; s += 1f)
                {
                    Vector3 p = At(s) - car.Body.position;
                    float sq = p.x * p.x + p.z * p.z;
                    if (sq < best) { best = sq; now = s; }
                }
                float moved = now - at;
                at = closed ? Mathf.Repeat(now, length) : now;
                gone += moved;
                float speed = limit[Mathf.Clamp(Mathf.FloorToInt((closed ? Mathf.Repeat(at + car.Speed * 0.25f, length) : Mathf.Min(length, at + car.Speed * 0.25f)) / ds), 0, limit.Length - 1)];
                Follow(At, at, speed);
                stuck = moved > 0.02f ? 0f : stuck + Time.fixedDeltaTime;
                if (stuck > 6f) throw new Exception($"car stuck at {car.Body.position.ToString("F0")}");
                if (Time.fixedTime - lastPhysics < Time.fixedDeltaTime * 2f) continue;
                lastPhysics = Time.fixedTime;
                yield return end;
                Measure();
                if (name == "Crown Loop" && !fast && car.SpeedKmh > 190f) { fast = true; yield return Shot("play_camera_fast.png"); }
                if (name == "Crown Loop" && !uphill && car.transform.forward.y > 0.06f && car.SpeedKmh > 50f && gone > 500f)
                {
                    uphill = true;
                    yield return Shot("play_camera_uphill.png");
                }
            }
            Log($"  drove {F(gone, 0)} of {F(length, 0)} m");
        }

        void Follow(Func<float, Vector3> at, float s, float speed)
        {
            float over = car.ForwardSpeed - speed;
            float brake = over > 1f && car.ForwardSpeed > 4f ? Mathf.Clamp01((over - 1f) * 0.25f) : 0f;
            float throttle = brake > 0f ? 0f : Mathf.Clamp01(-over * 0.35f + 0.12f);
            float lookahead = Mathf.Clamp(5f + 0.35f * car.Speed, 8f, 32f);
            Vector3 local = car.transform.InverseTransformPoint(at(s + lookahead));
            float alpha = Mathf.Atan2(local.x, local.z);
            float wheelAngle = Mathf.Atan(2f * WheelBase * Mathf.Sin(alpha) / lookahead) * Mathf.Rad2Deg;
            VehicleConfig c = car.Config;
            float t = Mathf.Clamp01(car.Speed / (c.steerFullSpeedKmh / 3.6f));
            float steer = Mathf.Clamp(wheelAngle / Mathf.Lerp(c.maxSteerAngle, c.minSteerAngle, Mathf.SmoothStep(0f, 1f, t)), -1f, 1f);
            input.SetOverride(throttle, brake, steer, false);
        }
    }
}
#endif

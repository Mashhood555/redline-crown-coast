#if UNITY_EDITOR
using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using Redline.Racing;
using Redline.UI;
using Redline.Vehicle;
using UnityEditor;
using UnityEngine;

namespace Redline.Events
{
    /// <summary>
    /// Editor only. REDLINE/Run Police and Drift Tests writes ../SourceAssets/Exports/police_tests.txt and leaves
    /// Play Mode. This part: the frame, a drifting autopilot and the drift events. The police part is in Police.
    /// </summary>
    public partial class ActivityTestRunner : MonoBehaviour
    {
        const float Fast = 4f;                  // fixedDeltaTime is unchanged, so the physics is identical
        const float TargetFps = 75f;
        const float WheelBase = 2.7f;

        EventManager events;
        DriftEventManager drift;
        RaceManager races;
        GameMenu menu;
        Hud hud;
        VehicleController car;
        VehicleInput input;
        StreamWriter file;
        string exports, only;
        int errors;
        readonly List<string> rows = new List<string>();
        readonly WaitForFixedUpdate step = new WaitForFixedUpdate();

        public void Begin(string sections)
        {
            only = sections;
            foreach (GameObject root in gameObject.scene.GetRootGameObjects())
            {
                if (menu == null) menu = root.GetComponentInChildren<GameMenu>();
                if (hud == null) hud = root.GetComponentInChildren<Hud>();
                if (events == null) events = root.GetComponentInChildren<EventManager>();
                if (drift == null) drift = root.GetComponentInChildren<DriftEventManager>();
                if (races == null) races = root.GetComponentInChildren<RaceManager>();
                FindPolice(root);
            }
            car = events.Car;
            input = events.Input;
            exports = Path.GetFullPath(Path.Combine(Application.dataPath, "../../SourceAssets/Exports"));
            string name = only == "measure" ? "drift_targets.txt" : only.Length == 0 ? "police_tests.txt" : "police_tests_part.txt";
            file = new StreamWriter(Path.Combine(exports, name)) { AutoFlush = true };
            Application.runInBackground = true;
            Application.logMessageReceived += CountErrors;
            events.UseRecords(TempSave("activity"));
            StartCoroutine(only == "measure" ? Measure() : RunAll());
        }

        static string TempSave(string name)
        {
            string path = Path.Combine(Application.temporaryCachePath, $"redline_test_{name}.json");
            File.Delete(path);
            return path;
        }

        void OnDestroy()
        {
            Application.logMessageReceived -= CountErrors;
            Time.timeScale = 1f;
            file?.Dispose();
        }

        void CountErrors(string message, string stack, LogType type)
        {
            if (type != LogType.Error && type != LogType.Exception && type != LogType.Assert) return;
            errors++;
            file?.WriteLine("  CONSOLE " + type + ": " + message + "\n" + stack);
        }

        void Log(string line) => file.WriteLine(line);
        static string F(float v, int decimals = 1) => v.ToString("F" + decimals, CultureInfo.InvariantCulture);
        static string T(float seconds) => EventManager.FormatTime(seconds);

        void Result(string test, string target, string measured, bool pass)
        {
            rows.Add($"{test} | {target} | {measured} | {(pass ? "PASS" : "FAIL")}");
            Log($"  {test}: {measured} {(pass ? "PASS" : "FAIL")}");
        }

        bool Wants(string section) => only.Length == 0 || only.Contains(section);

        IEnumerator RunAll()
        {
            Time.timeScale = Fast;
            yield return step;
            if (Wants("drift")) yield return Guard("Drift events", DriftTests());
            yield return PoliceSections();
            if (Wants("shots")) yield return Guard("Drift screens", DriftScreens());
            Log("== SUMMARY (test | target | measured | result) ==");
            foreach (string row in rows) Log(row);
            Log("Console errors during run: " + errors);
            Log("RUN COMPLETE");
            EditorApplication.isPlaying = false;
        }

        IEnumerator Guard(string name, IEnumerator test)
        {
            Log("== " + name.ToUpperInvariant() + " ==");
            var stack = new Stack<IEnumerator>();
            stack.Push(test);
            float start = Time.realtimeSinceStartup;
            while (stack.Count > 0)
            {
                bool moved;
                try { moved = stack.Peek().MoveNext(); }
                catch (Exception e) { rows.Add(name + " | - | NOT TESTED (" + e.Message + ") | -"); Log("  NOT TESTED: " + e); break; }
                if (!moved) { stack.Pop(); continue; }
                if (stack.Peek().Current is IEnumerator nested) { stack.Push(nested); continue; }
                if (Time.realtimeSinceStartup - start > 1500f)
                {
                    rows.Add(name + " | - | NOT TESTED (time limit) | -");
                    Log("  NOT TESTED: time limit");
                    break;
                }
                yield return stack.Peek().Current;
            }
            menu.Drive();
            races.Quit();
            drift.Quit();
            QuitPolice();
            races.AutoDrive = races.Spectate = false;
            input.ClearOverride();
            Time.timeScale = Fast;
        }

        IEnumerator Steps(float seconds)
        {
            for (float t = 0f; t < seconds; t += Time.fixedDeltaTime) yield return step;
        }

        static IEnumerator Real(float seconds)
        {
            for (float until = Time.realtimeSinceStartup + seconds; Time.realtimeSinceStartup < until;) yield return null;
        }

        IEnumerator Shot(string name)
        {
            yield return new WaitForEndOfFrame();
            Texture2D shot = ScreenCapture.CaptureScreenshotAsTexture();
            File.WriteAllBytes(Path.Combine(exports, name), shot.EncodeToPNG());
            Log($"  saved {name} {shot.width}x{shot.height}");
            Destroy(shot);
        }

        // ---------------------------------------------------------------- driving

        float SteerToward(Vector3 point, float lookahead)
        {
            Vector3 local = car.transform.InverseTransformPoint(point);
            float alpha = Mathf.Atan2(local.x, local.z);
            float wheelAngle = Mathf.Atan(2f * WheelBase * Mathf.Sin(alpha) / lookahead) * Mathf.Rad2Deg;
            VehicleConfig c = car.Config;
            float t = Mathf.Clamp01(car.Speed / (c.steerFullSpeedKmh / 3.6f));
            return Mathf.Clamp(wheelAngle / Mathf.Lerp(c.maxSteerAngle, c.minSteerAngle, Mathf.SmoothStep(0f, 1f, t)), -1f, 1f);
        }

        /// <summary>Speed for each route point: cornering at 7 m/s2, braking at 7 m/s2 before slow parts.</summary>
        static float[] Limits(RaceRouteData route, float cruise, float floor = 0f)
        {
            int n = route.centre.Length;
            var limit = new float[n];
            for (int i = 0; i < n; i++)
            {
                float s = i * route.spacing;
                float turn = Vector3.Angle(route.Direction(s - 8f), route.Direction(s + 8f)) * Mathf.Deg2Rad;
                limit[i] = turn < 0.01f ? cruise : Mathf.Min(cruise, Mathf.Max(floor, Mathf.Sqrt(7f * 16f / turn)));
            }
            for (int pass = 0; pass < 2; pass++)
                for (int i = n - 1; i >= 0; i--)
                {
                    float next = limit[route.Index(i + 1)];
                    limit[i] = Mathf.Min(limit[i], Mathf.Sqrt(next * next + 14f * route.spacing));
                }
            return limit;
        }

        /// <summary>
        /// Drives the current drift event: before a corner it flicks in with the handbrake, then holds the drift on
        /// the throttle while steering along the road. Ends when the event leaves the running state.
        /// </summary>
        IEnumerator DriftDrive(float cruise, float cornerDegrees, float floor, Action eachStep = null)
        {
            RaceRouteData route = drift.Data.route;
            float[] limit = Limits(route, cruise, floor);     // floor: the drifter carries speed into corners
            while (drift.State == DriftState.Countdown) yield return step;
            float s = route.Wrap(route.startS), flickLeft = 0f, cooldown = 0f, side = 0f, stuck = 0f;
            while (drift.State == DriftState.Running)
            {
                s = route.Nearest(car.Body.position, s, 24f, out float lateral);
                float half = route.HalfWidthAt(s);
                bool safe = Mathf.Abs(lateral) < half - 1f;
                float ahead = Vector3.SignedAngle(route.Direction(s + 4f), route.Direction(s + 30f), Vector3.up);
                cooldown -= Time.fixedDeltaTime;
                if (flickLeft <= 0f && cooldown <= 0f && safe && !car.IsHoldingDrift
                    && Mathf.Abs(ahead) > cornerDegrees && car.SpeedKmh > 40f)
                {
                    flickLeft = 0.45f;
                    side = Mathf.Sign(ahead);
                    cooldown = 2.5f;
                }
                float lookahead = Mathf.Clamp(5f + 0.35f * car.Speed, 8f, 32f);
                float steer = SteerToward(route.At(s + lookahead), lookahead);
                if (flickLeft > 0f)
                {
                    flickLeft -= Time.fixedDeltaTime;
                    input.SetOverride(1f, 0f, side, true);
                }
                else if (car.IsHoldingDrift && safe)
                    input.SetOverride(car.ForwardSpeed < cruise ? 0.85f : 0.35f, 0f, steer, false);
                else
                {
                    float target = limit[route.Index(Mathf.FloorToInt(route.Wrap(s + car.Speed * 0.3f) / route.spacing))];
                    float over = car.ForwardSpeed - target;
                    float brake = over > 1f && car.ForwardSpeed > 4f ? Mathf.Clamp01((over - 1f) * 0.25f) : 0f;
                    input.SetOverride(brake > 0f ? 0f : Mathf.Clamp01(-over * 0.35f + 0.12f), brake, steer, false);
                }
                yield return step;
                eachStep?.Invoke();
                stuck = car.Speed > 2f ? 0f : stuck + Time.fixedDeltaTime;
                if (stuck > 3f)
                {
                    // Back on the road, as the reset key and a short reverse would do.
                    car.Teleport(route.At(s + 8f) + Vector3.up * 0.2f, Quaternion.LookRotation(route.Direction(s + 8f)));
                    stuck = 0f;
                    stuckResets++;
                }
            }
        }

        int stuckResets;

        // ---------------------------------------------------------------- calibration

        /// <summary>Drives both routes several ways and sets stars, rival targets and time limit from the best run.</summary>
        IEnumerator Measure()
        {
            Time.timeScale = Fast;
            yield return step;
            for (int route = 0; route < drift.Events.Count; route++)
            {
                DriftEventData data = drift.Events[route];
                data.timeLimit = 900f;
                float best = 0f, time = 0f, cruiseAt = 0f, cornerAt = 0f, floorAt = 0f;
                // City corners are tight: try carrying more speed into them. The descent's best is known.
                (float cruise, float corner, float floor)[] tries = route == 0
                    ? new[] { (22f, 20f, 11f), (22f, 35f, 11f), (22f, 20f, 14f), (22f, 35f, 14f), (26f, 35f, 14f), (22f, 35f, 17f) }
                    : new[] { (20f, 15f, 0f) };
                foreach ((float cruise, float corner, float floor) in tries)
                {
                    stuckResets = 0;
                    menu.StartDrift(route, DriftKind.Run, Difficulty.Normal);
                    yield return DriftDrive(cruise, corner, floor);
                    Log($"{data.title} cruise {cruise} m/s, corners over {corner}, entry {floor} m/s: {F(drift.Total, 0)} pts, " +
                        $"{T(drift.RunTime)}, finish {drift.ReachedFinish}, stuck resets {stuckResets}");
                    if (drift.ReachedFinish && drift.Total > best)
                    { best = drift.Total; time = drift.RunTime; cruiseAt = cruise; cornerAt = corner; floorAt = floor; }
                    drift.Quit();
                    yield return step;
                }
                if (best <= 0f) { Log($"{data.title}: no run scored, values unchanged"); continue; }
                data.stars = new[] { Round(best * 0.35f), Round(best * 0.65f), Round(best) };
                data.targets = new[] { Round(best * 0.5f), Round(best * 0.75f), Round(best * 1.05f) };
                data.referenceTime = Mathf.Round(time);
                data.timeLimit = Mathf.Ceil(time * 1.35f / 10f) * 10f;
                EditorUtility.SetDirty(data);
                Log($"SET {data.title} (best {F(best, 0)} pts in {T(time)} at cruise {cruiseAt}, corner {cornerAt}, entry {floorAt}): stars " +
                    $"{string.Join("/", data.stars)}, targets {string.Join("/", data.targets)}, limit {data.timeLimit} s");
            }
            AssetDatabase.SaveAssets();
            Log("RUN COMPLETE");
            EditorApplication.isPlaying = false;
        }

        static float Round(float points) => Mathf.Max(100f, Mathf.Round(points / 100f) * 100f);
    }
}
#endif

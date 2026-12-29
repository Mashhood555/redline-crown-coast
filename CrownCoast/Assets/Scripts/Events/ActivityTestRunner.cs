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
    /// Play Mode. This part: the frame, the driving helpers and the drift events. The police part is in Police.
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
            string name = only.Length == 0 ? "police_tests.txt" : "police_tests_part.txt";
            file = new StreamWriter(Path.Combine(exports, name)) { AutoFlush = true };
            Application.runInBackground = true;
            Application.logMessageReceived += CountErrors;
            events.UseRecords(TempSave("activity"));
            StartCoroutine(RunAll());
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
    }
}
#endif

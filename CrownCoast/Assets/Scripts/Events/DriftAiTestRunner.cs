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
using UnityEngine.Rendering;

namespace Redline.Events
{
    /// <summary>
    /// Editor only (REDLINE/Run Drift AI Tests ...). Appends to ../SourceAssets/Exports/drift_ai_tests.txt:
    /// every rival alone on every route before or after training, full events with an autopilot player, and the
    /// frame rate with six cars drifting. Leaves Play Mode when done.
    /// </summary>
    public class DriftAiTestRunner : MonoBehaviour
    {
        const float TargetFps = 75f;

        DriftEventManager drift;
        EventManager events;
        RaceManager races;
        GameMenu menu;
        Hud hud;
        RivalCar prefab;
        VehicleController car;
        VehicleInput input;
        StreamWriter file;
        string exports;
        int errors, fails;
        readonly WaitForFixedUpdate step = new WaitForFixedUpdate();

        public void Begin(string section, DriftEventManager manager, EventManager eventManager, RaceManager raceManager,
                          GameMenu gameMenu, Hud gameHud, RivalCar rivalPrefab)
        {
            drift = manager;
            events = eventManager;
            races = raceManager;
            menu = gameMenu;
            hud = gameHud;
            prefab = rivalPrefab;
            car = events.Car;
            input = events.Input;
            exports = Path.GetFullPath(Path.Combine(Application.dataPath, "../../SourceAssets/Exports"));
            file = new StreamWriter(Path.Combine(exports, "drift_ai_tests.txt"), true) { AutoFlush = true };
            Application.runInBackground = true;
            Application.logMessageReceived += CountErrors;
            UseTemporarySave();
            StartCoroutine(Run(section));
        }

        void UseTemporarySave()
        {
            string path = Path.Combine(Application.temporaryCachePath, "redline_test_driftai.json");
            File.Delete(path);
            events.UseRecords(path);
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
        static string F(float v, int decimals = 0) => v.ToString("F" + decimals, CultureInfo.InvariantCulture);

        void Result(string test, string measured, bool pass)
        {
            if (!pass) fails++;
            Log($"  {(pass ? "PASS" : "FAIL")}  {test}: {measured}");
        }

        IEnumerator Run(string section)
        {
            yield return step;
            Log($"== {section.ToUpperInvariant()}  ({DateTime.Now:yyyy-MM-dd HH:mm}) ==");
            string[] parts = section.Split(' ');
            if (parts[0] == "solo")
            {
                // "solo <untrained|trained> <difficulty> <timescale>"
                Time.timeScale = float.Parse(parts[3], CultureInfo.InvariantCulture);
                var difficulty = (Difficulty)Enum.Parse(typeof(Difficulty), parts[2], true);
                for (int route = 0; route < drift.Events.Count; route++)
                    yield return Solo(route, parts[1] == "trained", difficulty);
            }
            else if (parts[0] == "events") yield return Events();
            else if (parts[0] == "shots") yield return Screens();
            else if (parts[0] == "fps") yield return FrameRate();
            Log($"Failed checks: {fails}. Console errors: {errors}.");
            Log("RUN COMPLETE\n");
            EditorApplication.isPlaying = false;
        }

        // ---------------------------------------------------------------- each rival alone on each route

        class Solo5
        {
            public VehicleController car;
            public DriftDriver driver;
            public readonly DriftRun run = new DriftRun();
            public float[] cornerAll, cornerDrift;
            public float offRoad;
            public bool done, trained;
        }

        IEnumerator Solo(int route, bool trained, Difficulty difficulty)
        {
            DriftEventData data = drift.Events[route];
            var corners = DriftDriver.FindCorners(data.route);
            if (data.barriers >= 0) races.ShowBarriers(data.barriers, true);
            car.Body.excludeLayers = 1 << 2;
            foreach (Collider c in car.GetComponentsInChildren<Collider>(true)) c.excludeLayers = 1 << 2;

            var field = new List<Solo5>();
            RaceRouteData r = data.route;
            float start = r.Wrap(r.startS - 6f);
            for (int i = 0; i < DriverStyle.All.Length; i++)
            {
                RivalCar made = Instantiate(prefab, transform);
                made.ApplyColour(DriverStyle.All[i].colour);
                // Ghosted so that five runs can share the road.
                made.car.Body.excludeLayers = 1 << 2;
                foreach (Collider c in made.GetComponentsInChildren<Collider>(true)) c.excludeLayers = 1 << 2;
                var t = new Solo5 { car = made.car, driver = made.GetComponent<DriftDriver>() };
                t.cornerAll = new float[corners.Count];
                t.cornerDrift = new float[corners.Count];
                field.Add(t);
            }
            yield return step;
            for (int i = 0; i < field.Count; i++)
            {
                Solo5 t = field[i];
                t.car.Teleport(r.Point(start, 0f) + Vector3.up * 0.1f, Quaternion.LookRotation(r.Direction(start)));
                t.run.Start(t.car, r, corners, events.Map);
                float[] genes = trained ? data.drivers.Genes(i, corners, out t.trained) : DriftGenes.Untrained(corners);
                t.driver.Begin(r, corners, genes, t.run.Progress);
                data.drivers.Apply(t.driver, difficulty);
            }

            float time = 0f;
            while (time < data.timeLimit && field.Any(t => !t.done))
            {
                yield return step;
                time += Time.fixedDeltaTime;
                foreach (Solo5 t in field)
                {
                    if (t.done) continue;
                    float all = t.run.CornerDistance, sideways = t.run.DriftDistance;
                    t.run.Step(Time.fixedDeltaTime);
                    for (int c = 0; c < corners.Count; c++)
                        if (t.run.Progress >= corners[c].from && t.run.Progress <= corners[c].to)
                        {
                            t.cornerAll[c] += t.run.CornerDistance - all;
                            t.cornerDrift[c] += t.run.DriftDistance - sideways;
                        }
                    if (t.run.OffRoad) t.offRoad += Time.fixedDeltaTime;
                    if (t.run.Finished) { t.done = true; t.driver.Park = true; }
                }
            }

            Log($"{data.title}, {(trained ? "trained" : "untrained")}, {difficulty}, time scale {F(Time.timeScale)}");
            Log("  rival   | score | corner distance at 15-50 deg | longest drift s | wall hits | spins | finish time | off road s");
            for (int i = 0; i < field.Count; i++)
            {
                Solo5 t = field[i];
                t.run.scorer.Bank();
                string finish = t.run.Finished ? EventManager.FormatTime(t.run.Time) : $"DNF at {F(t.run.Progress)} of {F(r.lapLength)} m";
                Log($"  {DriverStyle.All[i].name,-7} | {F(t.run.Total),5} | {F(t.run.Share * 100f),3} % | {F(t.run.LongestDrift, 1),5} | " +
                    $"{t.run.WallHits,2} | {t.run.Spins,2} | {finish} | {F(t.offRoad, 1)}" + (trained && !t.trained ? "  (NO TRAINED GENES)" : ""));
                Log("      per corner %: " + string.Join(" ", Enumerable.Range(0, corners.Count)
                    .Select(c => t.cornerAll[c] > 0f ? F(100f * t.cornerDrift[c] / t.cornerAll[c]) : "-")));
                if (trained)
                    Result($"{data.title} {DriverStyle.All[i].name} {difficulty}", "at least 40 % drifting, at most 2 wall hits, finishes",
                        t.run.Share >= 0.4f && t.run.WallHits <= 2 && t.run.Finished);
            }
            foreach (Solo5 t in field) Destroy(t.car.gameObject);
            if (data.barriers >= 0) races.ShowBarriers(data.barriers, false);
            yield return null;
        }

        // ---------------------------------------------------------------- full events

        IEnumerator Events()
        {
            Time.timeScale = 3f;       // the physics step is unchanged
            foreach (DriftKind kind in new[] { DriftKind.Tandem, DriftKind.Battle })
                for (int n = 0; n < 3; n++)
                    yield return Event(kind, n % 2, n * 2, null);
        }

        IEnumerator Screens()
        {
            PlayModeWindow.SetCustomRenderingResolution(1920, 1080, "Drift AI 1080p");
            yield return null;
            yield return Event(DriftKind.Tandem, 0, 0, "tandem_1.png");
            yield return Event(DriftKind.Tandem, 1, 1, "tandem_2.png");
            yield return Event(DriftKind.Battle, 0, 0, "battle_city.png");
            yield return Event(DriftKind.Battle, 1, 0, "battle_mountain.png");
        }

        IEnumerator Event(DriftKind kind, int route, int rival, string picture)
        {
            UseTemporarySave();
            bool ready = false;
            void Ready() => ready = true;
            drift.ResultReady += Ready;
            drift.AutoDrive = true;
            menu.StartDrift(route, kind, Difficulty.Normal, rival);
            string title = $"{drift.Data.title} {kind}" + (kind == DriftKind.Tandem ? " with " + DriverStyle.All[rival].name : "");
            var entries = drift.Field.ToArray();
            var still = new float[entries.Length];
            var longestStill = new float[entries.Length];
            var peak = new float[entries.Length];
            var where = new string[entries.Length];
            float together = 0f, best = 0f;
            int unsorted = 0;
            byte[] shot = null;
            while (drift.State != DriftState.Finished)
            {
                yield return step;
                if (drift.State == DriftState.Countdown) continue;
                for (int i = 0; i < entries.Length; i++)
                {
                    DriftEntry e = entries[i];
                    bool moving = !e.started || e.done || e.car.Speed > 1.5f;
                    still[i] = moving ? 0f : still[i] + Time.fixedDeltaTime;
                    if (still[i] > longestStill[i])
                    {
                        longestStill[i] = still[i];
                        where[i] = $"at {F(e.run.Progress)} m, t {F(drift.RunTime)} s, {(e.driver != null ? e.driver.State.ToString() : "pilot")}";
                    }
                    if (e.started && !e.done) peak[i] = Mathf.Max(peak[i], e.car.DriftAngle);
                }
                for (int i = 1; i < drift.Entries; i++)
                    if (drift.Ranking[i - 1].score < drift.Ranking[i].score) unsorted++;
                if (drift.TandemActive) together += Time.fixedDeltaTime;

                if (picture == null) continue;
                float seen = Sideways(entries);
                if (seen <= best + 2f) continue;
                best = seen;
                yield return new WaitForEndOfFrame();
                Texture2D image = ScreenCapture.CaptureScreenshotAsTexture();
                shot = image.EncodeToPNG();
                Destroy(image);
            }
            if (picture != null)
            {
                if (shot != null) File.WriteAllBytes(Path.Combine(exports, picture), shot);
                Log($"  {picture}: " + (shot != null ? $"saved, picture score {F(best)}" : "NOT TESTED, no rival drifted in view"));
            }
            for (float until = Time.realtimeSinceStartup + 20f; !ready && Time.realtimeSinceStartup < until;) yield return step;
            drift.ResultReady -= Ready;
            yield return null;

            if (picture == null)
            {
                Log($"    {title}: " + string.Join("; ", entries.Select((e, i) => $"{e.name} walls {e.run.WallHits} spins {e.run.Spins} " +
                    $"finish {(e.run.Finished ? F(e.run.Time) + " s" : "no")} still {F(longestStill[i], 1)} s" +
                    (longestStill[i] > 3f ? " (" + where[i] + ")" : ""))));
                bool finished = entries.All(e => e.run.Finished);
                Result($"{title}: no stuck cars", $"finished {entries.Count(e => e.run.Finished)}/{entries.Length}, rivals put back " +
                    $"{drift.RivalResets}, longest standstill {F(longestStill.Max(), 1)} s",
                    finished && drift.RivalResets == 0 && longestStill.Max() < 8f);
                var order = drift.Ranking.Take(drift.Entries).ToArray();
                bool sorted = unsorted == 0 && order.Zip(order.Skip(1), (a, b) => a.score >= b.score).All(x => x);
                Result($"{title}: ranking", string.Join(", ", order.Select(e => $"{e.name} {F(e.score)}")) +
                    $"; player place {drift.Position}, unsorted steps {unsorted}",
                    sorted && order[drift.Position - 1].isPlayer && order.Select(e => e.name).Distinct().Count() == entries.Length
                    && entries.All(e => e.score == e.run.Total));
                Result($"{title}: live drifting", "peak slip " + string.Join("/", peak.Select(p => F(p))) +
                    $" deg, tandem x1.5 active {F(together, 1)} s, result page {menu.Page}",
                    ready && menu.Page == MenuPage.DriftResult && entries.Skip(1).All(e => e.score > 0f));
            }

            menu.Controls[menu.Controls.Count - 1].GetComponent<UnityEngine.UI.Button>().onClick.Invoke();    // Continue
            drift.AutoDrive = false;
            for (int i = 0; i < 3; i++) yield return step;
            if (picture != null) yield break;
            int left = entries.Skip(1).Count(e => e.car.gameObject.activeSelf);
            int smoke = entries.Skip(1).Sum(e => e.car.GetComponent<TyreSmoke>().Alive);
            int marks = entries.Skip(1).Sum(e => e.marks.SectionsWritten);
            Result($"{title}: cleaned up", $"state {drift.State}, rivals left {left}, smoke {smoke}, rival mark sections {marks}, " +
                $"input locked {input.Locked}, override {input.OverrideActive}, events suspended {events.Suspended}",
                drift.State == DriftState.Idle && left == 0 && smoke == 0 && marks == 0 && !input.Locked && !input.OverrideActive
                && !events.Suspended && car.Body.constraints == RigidbodyConstraints.None);
        }

        /// <summary>How good a picture this is: rivals in view, close and sideways.</summary>
        float Sideways(DriftEntry[] entries)
        {
            Camera view = Camera.main;
            float score = 0f;
            for (int i = 1; i < entries.Length; i++)
            {
                DriftEntry e = entries[i];
                if (!e.started || e.done || e.car.DriftAngle < 20f || e.car.DriftAngle > 60f) continue;
                // Sideways to the eye: the nose points well away from both the road and the camera, on its wheels.
                Vector3 nose = Vector3.ProjectOnPlane(e.car.transform.forward, Vector3.up);
                float offRoad = Vector3.Angle(nose, Vector3.ProjectOnPlane(drift.Data.route.Direction(e.run.Progress), Vector3.up));
                float offView = Vector3.Angle(nose, Vector3.ProjectOnPlane(view.transform.forward, Vector3.up));
                if (e.car.transform.up.y < 0.97f || offRoad < 15f || offRoad > 80f || offView < 35f || offView > 100f) continue;
                Vector3 p = view.WorldToViewportPoint(e.car.Body.position + Vector3.up * 0.6f);
                if (p.z < 5f || p.z > 45f || p.x < 0.15f || p.x > 0.85f || p.y < 0.15f || p.y > 0.75f) continue;
                if (Physics.Linecast(view.transform.position, e.car.Body.position + Vector3.up * 0.8f, ~(1 << 2) & ~(1 << car.gameObject.layer)))
                    continue;
                // Not hidden behind, or merged with, the player's own car.
                Vector3 own = view.WorldToViewportPoint(car.Body.position + Vector3.up * 0.6f);
                if (Mathf.Abs(p.x - own.x) < 0.17f && p.z > own.z - 3f) continue;
                score += offView * (1.6f - p.z / 45f);
            }
            if (score > 0f && car.DriftAngle > 15f) score += 10f;
            return score;
        }

        // ---------------------------------------------------------------- frame rate

        IEnumerator FrameRate()
        {
            PlayModeWindow.SetCustomRenderingResolution(1920, 1080, "Drift AI 1080p");
            QualitySettings.vSyncCount = 0;
            Application.targetFrameRate = -1;
            Time.timeScale = 1f;
            for (float until = Time.realtimeSinceStartup + 30f; !UnityEditorInternal.InternalEditorUtility.isApplicationActive
                 && Time.realtimeSinceStartup < until;)
                yield return null;

            // Six cars doing donuts round each other in front of the camera: all drifting, all smoking.
            menu.StartDrift(0, DriftKind.Battle, Difficulty.Normal);
            while (drift.State != DriftState.Running || drift.RunTime < 6f) yield return step;
            RaceRouteData route = drift.Data.route;
            var entries = drift.Field.ToArray();
            for (int i = 0; i < entries.Length; i++)
            {
                if (entries[i].driver != null) entries[i].driver.Stop();
                float s = route.Wrap(route.startS + 40f + 9f * (i / 2));
                entries[i].car.Teleport(route.Point(s, i % 2 == 0 ? -2.8f : 2.8f) + Vector3.up * 0.1f,
                    Quaternion.LookRotation(route.Direction(s)));
            }
            yield return Measure("6 cars doing donuts together", entries, 12f, () =>
            {
                for (int i = 0; i < entries.Length; i++)
                {
                    VehicleInput driver = i == 0 ? input : entries[i].car.GetComponent<VehicleInput>();
                    driver.SetOverride(1f, 0f, i % 2 == 0 ? 1f : -1f, true);
                }
                return true;
            });
            drift.Quit();
            input.ClearOverride();

            for (int n = 0; n < 2; n++)
            {
                drift.AutoDrive = true;
                menu.StartDrift(n, DriftKind.Battle, Difficulty.Normal);
                while (drift.State != DriftState.Running || drift.RunTime < 5.5f) yield return step;
                entries = drift.Field.ToArray();
                yield return Measure($"Drift Battle, {drift.Data.title}", entries, 45f, () => drift.State == DriftState.Running);
                drift.Quit();
                drift.AutoDrive = false;
                yield return step;
            }
        }

        IEnumerator Measure(string name, DriftEntry[] entries, float seconds, Func<bool> drive)
        {
            yield return null;
            int frames = 0, maxDrifting = 0, maxSmoke = 0;
            float worst = 0f, total = 0f;
            bool focused = true;
            while (total < seconds && drive())
            {
                yield return null;
                frames++;
                total += Time.unscaledDeltaTime;
                worst = Mathf.Max(worst, Time.unscaledDeltaTime);
                focused &= UnityEditorInternal.InternalEditorUtility.isApplicationActive;
                maxDrifting = Mathf.Max(maxDrifting, entries.Count(e => e.car.DriftAngle > 12f && e.car.Speed > 2f));
                maxSmoke = Mathf.Max(maxSmoke, entries.Sum(e => e.car.GetComponent<TyreSmoke>().Alive));
            }
            float fps = frames / total;
            string numbers = $"{F(fps, 1)} FPS average, worst frame {F(worst * 1000f, 1)} ms, {Screen.width}x{Screen.height}, " +
                             $"most cars sliding at once {maxDrifting}, most smoke particles {maxSmoke}, {F(total)} s";
            if (!focused || Screen.width != 1920) Log($"  NOT TESTED  Frame rate, {name}: Unity was not in front ({numbers})");
            else Result($"Frame rate, {name}", numbers, fps >= TargetFps);
        }
    }
}
#endif

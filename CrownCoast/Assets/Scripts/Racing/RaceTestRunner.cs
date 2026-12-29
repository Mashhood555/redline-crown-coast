#if UNITY_EDITOR
using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using Redline.Events;
using Redline.UI;
using Redline.Vehicle;
using UnityEditor;
using UnityEngine;
using UnityEngine.Profiling;
using UnityEngine.UI;

namespace Redline.Racing
{
    /// <summary>Counts hard body hits on things that are not cars.</summary>
    public class RaceHitCounter : MonoBehaviour
    {
        public int Walls;
        public string Last = "";

        void OnCollisionEnter(Collision c)
        {
            if (c.rigidbody != null || c.relativeVelocity.magnitude < 3f || c.contactCount == 0) return;
            if (Mathf.Abs(c.GetContact(0).normal.y) > 0.5f) return;
            Walls++;
            Last = $"{c.collider.name} at {transform.position.ToString("F0")}";
        }
    }

    /// <summary>Editor only. REDLINE/Run Race Tests writes ../SourceAssets/Exports/race_tests.txt and leaves Play Mode.</summary>
    public class RaceTestRunner : MonoBehaviour
    {
        const float Fast = 4f;                 // fixedDeltaTime is unchanged, so the physics is identical
        const float TargetFps = 75f;
        const int Loop = 0, City = 1, Mountain = 2;

        RaceManager races;
        EventManager events;
        GameMenu menu;
        Hud hud;
        VehicleController car;
        VehicleInput input;
        StreamWriter file;
        string exports, only;
        int errors;
        readonly List<string> rows = new List<string>();
        readonly WaitForFixedUpdate step = new WaitForFixedUpdate();
        readonly Collider[] overlaps = new Collider[16];

        public void Begin(RaceManager manager, string sections)
        {
            races = manager;
            only = sections;
            FindSceneObjects();
            car = events.Car;
            input = events.Input;
            exports = Path.GetFullPath(Path.Combine(Application.dataPath, "../../SourceAssets/Exports"));
            file = new StreamWriter(Path.Combine(exports, only.Length == 0 ? "race_tests.txt" : "race_tests_part.txt")) { AutoFlush = true };
            Application.runInBackground = true;
            Application.logMessageReceived += CountErrors;
            events.UseRecords(TempSave("race"));
            StartCoroutine(RunAll());
        }

        void FindSceneObjects()
        {
            foreach (GameObject root in gameObject.scene.GetRootGameObjects())
            {
                if (menu == null) menu = root.GetComponentInChildren<GameMenu>();
                if (hud == null) hud = root.GetComponentInChildren<Hud>();
                if (events == null) events = root.GetComponentInChildren<EventManager>();
            }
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
            if (Wants("routes")) yield return Guard("Routes", RouteChecks());
            if (Wants("ai")) yield return Guard("Rival finishes", RivalFinishes());
            if (Wants("race")) yield return Guard("Player race", PlayerRace());
            if (Wants("elim")) yield return Guard("Elimination", Elimination());
            if (Wants("rules")) yield return Guard("Race rules", Rules());
            if (Wants("leak")) yield return Guard("Quit and restart", Leaks());
            if (Wants("save")) yield return Guard("Save file", SaveFile());
            if (Wants("shots")) yield return Guard("Screens", Screens());
            if (Wants("fps")) yield return Guard("Frame rate", FrameRate());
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
            races.AutoDrive = races.Spectate = false;
            races.CatchUpEnabled = true;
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

        /// <summary>The player's car somewhere no race goes, for runs without it.</summary>
        void Park()
        {
            RoadMap.Road dock = events.Map.roads.First(r => r.name == "Dock Road");
            car.Teleport(dock.points[dock.points.Length / 2] + Vector3.up * 0.1f, Quaternion.identity);
        }

        IEnumerator RouteChecks()
        {
            yield return null;
            foreach (RaceRouteData route in races.Routes)
            {
                float longest = 0f, off = 0f;
                int n = route.centre.Length;
                for (int i = 0; i < n; i++)
                {
                    if (i + 1 < n || route.closed) longest = Mathf.Max(longest, Vector3.Distance(route.centre[i], route.centre[(i + 1) % n]));
                    off = Mathf.Max(off, events.Map.OffRoad(route.Point(i * route.spacing, route.line[i])));
                }
                Result($"Route {route.title} is continuous and on the road", "step <= 5.5 m, line off road <= 0.5 m",
                    $"{F(route.lapLength, 0)} m x{route.laps}, {route.checkpoints.Length} checkpoints, step {F(longest, 2)} m, off {F(off, 2)} m",
                    longest <= 5.5f && off <= 0.5f);
            }
        }

        // ---------------------------------------------------------------- rivals alone

        class Watch
        {
            public float offRoad;
            public int inside, nan;
            public string where = "";
        }

        void Observe(Watch watch)
        {
            foreach (Racer r in races.Racers)
            {
                if (!r.active) continue;
                Vector3 p = r.car.Body.position, v = r.car.Body.linearVelocity;
                if (float.IsNaN(p.x + p.y + p.z + v.x + v.y + v.z) || float.IsInfinity(v.sqrMagnitude)) watch.nan++;
                watch.offRoad = Mathf.Max(watch.offRoad, events.Map.OffRoad(p));
                // A sphere in the middle of the car that touches solid scenery means the car is inside it.
                int count = Physics.OverlapSphereNonAlloc(p + r.car.transform.up * 0.75f, 0.35f, overlaps, ~(1 << 2),
                    QueryTriggerInteraction.Ignore);
                for (int i = 0; i < count; i++)
                    if (overlaps[i].attachedRigidbody == null && !(overlaps[i] is TerrainCollider))
                    {
                        watch.inside++;
                        watch.where = $"{r.name} in {overlaps[i].name} at {p.ToString("F0")}";
                    }
            }
        }

        static RaceHitCounter Counter(Racer r)
        {
            if (!r.car.TryGetComponent(out RaceHitCounter c)) c = r.car.gameObject.AddComponent<RaceHitCounter>();
            c.Walls = 0;
            return c;
        }

        IEnumerator RivalFinishes()
        {
            races.Spectate = true;
            races.CatchUpEnabled = false;
            var averages = new float[3];
            for (int route = 0; route < 3; route++)
                for (int d = 0; d < 3; d++)
                {
                    Park();
                    races.Begin(route, RaceMode.Race, (Difficulty)d);
                    var counters = races.Racers.Select(Counter).ToArray();
                    var watch = new Watch();
                    float limit = races.Route.TotalDistance / 18f + 40f;
                    int tick = 0;
                    while (races.RaceTime < limit && races.Racers.Any(r => !r.finished))
                    {
                        yield return step;
                        if (++tick % 10 == 0) Observe(watch);
                    }
                    var line = new List<string>();
                    bool finished = true, resets = true;
                    float total = 0f;
                    for (int i = 0; i < races.Racers.Count; i++)
                    {
                        Racer r = races.Racers[i];
                        finished &= r.finished;
                        resets &= r.driver.Resets <= 1;
                        total += r.finished ? r.finishTime : limit;
                        line.Add($"{r.name} {(r.finished ? T(r.finishTime) : $"DNF at {F(r.progress, 0)} m {r.car.Body.position.ToString("F0")}")}" +
                                 $" (resets {r.driver.Resets}, walls {counters[i].Walls}{(counters[i].Walls > 0 ? " " + counters[i].Last : "")})");
                    }
                    averages[d] += total / races.Racers.Count;
                    string title = $"{races.Route.title} {(Difficulty)d}";
                    Log($"  TIMES {title}: " + string.Join(", ", line));
                    Result($"{title}: all 5 finish", "all finish, <= 1 reset each",
                        $"{races.Racers.Count(r => r.finished)}/5, most resets {races.Racers.Max(r => r.driver.Resets)}", finished && resets);
                    Result($"{title}: no scenery or NaN", "never inside scenery, no NaN",
                        $"inside {watch.inside} {watch.where}, NaN {watch.nan}, furthest off road {F(watch.offRoad)} m",
                        watch.inside == 0 && watch.nan == 0);
                    races.Quit();
                    yield return step;
                }
            Result("Difficulty pace", "Hard < Normal < Easy by 4 % or more",
                $"mean finish Easy {T(averages[0] / 3f)}, Normal {T(averages[1] / 3f)}, Hard {T(averages[2] / 3f)}",
                averages[2] < averages[1] * 0.96f && averages[1] < averages[0] * 0.96f);
        }

        // ---------------------------------------------------------------- with the player

        IEnumerator PlayerRace()
        {
            races.AutoDrive = true;
            foreach (int route in new[] { City, Mountain })
            {
                events.UseRecords(TempSave("race"));
                bool ready = false;
                void Ready() => ready = true;
                races.ResultReady += Ready;
                menu.Drive();
                menu.StartRace(route, RaceMode.Race, Difficulty.Normal);
                Racer player = races.Player;
                bool sixth = races.PlayerPosition == 6;
                Vector3 grid = car.Body.position;
                yield return Steps(2f);
                float held = Vector3.Distance(grid, car.Body.position);
                int lapSeen = 1, wrongOrder = 0, hudBad = 0, dots = 0, tick = 0;
                while (!ready && races.RaceTime < 400f)
                {
                    yield return step;
                    if (++tick % 25 != 0 || races.State != RaceState.Running) continue;
                    lapSeen = Mathf.Max(lapSeen, races.Lap);
                    dots = Mathf.Max(dots, hud.Minimap.DotsShown);
                    int better = races.Racers.Count(r => r != player && (r.finished || r.progress > player.progress));
                    if (better + 1 != races.PlayerPosition) wrongOrder++;
                    if (!hud.Race.Visible) hudBad++;
                }
                races.ResultReady -= Ready;
                Result($"{races.Route.title}: grid and countdown", "player 6th, car held", $"6th {sixth}, moved {F(held, 2)} m in countdown",
                    sixth && held < 0.3f);
                bool finished = player.finished;
                int position = races.PlayerPosition;
                Result($"{races.Route.title}: player finishes", "all laps and checkpoints",
                    $"finished {finished} {(finished ? T(player.finishTime) : "")}, lap {lapSeen}/{races.Route.laps}, checkpoints {player.checkpoints}, position {position}",
                    finished && lapSeen == races.Route.laps && player.checkpoints == races.Route.checkpoints.Length * races.Route.laps);
                Result($"{races.Route.title}: live positions, HUD and dots", "order matches progress, HUD shown, 5 dots",
                    $"wrong {wrongOrder}, HUD hidden {hudBad}, dots {dots}", wrongOrder == 0 && hudBad == 0 && dots == 5);
                Result($"{races.Route.title}: result screen", "opens, order by time", $"page {menu.Page}, medal {races.Medal}",
                    menu.Page == MenuPage.Result && Ordered() && races.Medal == (position <= 3 ? 4 - position : 0));
                SaveData.RaceRecord record = events.Records.GetRace(RaceManager.RecordId(races.Route, RaceMode.Race, Difficulty.Normal));
                Result($"{races.Route.title}: best result saved", "position and time",
                    record == null ? "none" : $"{record.position}, {T(record.time)}", record != null && record.position == position);
                menu.Continue();
                yield return step;
                Result($"{races.Route.title}: Continue", "free roam, rivals gone", $"state {races.State}, events suspended {events.Suspended}, {Rivals()} rivals out",
                    races.State == RaceState.Idle && !events.Suspended && Rivals() == 0 && !input.Locked);
            }
        }

        bool Ordered()
        {
            var order = races.Standings.Where(r => r.finished).Select(r => r.finishTime).ToList();
            return order.SequenceEqual(order.OrderBy(t => t));
        }

        int Rivals() => races.GetComponentsInChildren<RivalCar>(false).Length;

        IEnumerator Elimination()
        {
            // Without the player: the whole field, down to one.
            races.Spectate = true;
            races.CatchUpEnabled = false;
            Park();
            races.Begin(City, RaceMode.Elimination, Difficulty.Normal);
            var times = new List<float>();
            int active = 5;
            while (races.RaceTime < 240f && races.Racers.Count(r => r.active && !r.finished) > 0)
            {
                yield return step;
                int now = races.Racers.Count(r => !r.eliminated);
                if (now < active) { active = now; times.Add(races.RaceTime); }
            }
            Result("Elimination: field of 5 down to one", "one out every 40 s, one winner",
                $"out at {string.Join(", ", times.Select(t => F(t, 0)))} s, finished {races.Racers.Count(r => r.finished)}",
                times.Count == 4 && times.Select((t, i) => Mathf.Abs(t - 40f * (i + 1))).All(e => e < 0.5f) && races.Racers.Count(r => r.finished) == 1);
            races.Quit();

            races.Spectate = false;
            races.CatchUpEnabled = true;
            races.AutoDrive = true;
            foreach (int route in new[] { City, Loop })
            {
                events.UseRecords(TempSave("race"));
                bool ready = false, warned = false;
                void Ready() => ready = true;
                races.ResultReady += Ready;
                menu.Drive();
                menu.StartRace(route, RaceMode.Elimination, Difficulty.Easy);
                Racer player = races.Player;
                while (!ready && races.RaceTime < 260f)
                {
                    yield return step;
                    warned |= hud.Race.WarningText == "YOU ARE LAST!";
                }
                races.ResultReady -= Ready;
                int left = races.Racers.Count(r => !r.eliminated);
                int expected = player.eliminated ? left + 1 : 1;
                Result($"Elimination {races.Route.title} with the player", "ends with the right place",
                    $"ready {ready}, {(player.eliminated ? "out" : "won")} at {F(player.eliminated ? player.eliminatedAt : player.finishTime, 0)} s, place {races.PlayerPosition}, {left} left, last-place warning seen {warned}",
                    ready && races.PlayerPosition == expected && menu.Page == MenuPage.Result && (!player.eliminated || warned));
                menu.Continue();
                yield return step;
            }

            // The warning itself: hold the player back.
            races.AutoDrive = false;
            menu.StartRace(City, RaceMode.Elimination, Difficulty.Easy);
            while (races.State == RaceState.Countdown) yield return step;
            input.SetOverride(0f, 0f, 0f, true);
            yield return Steps(10f);
            string warning = hud.Race.WarningText;
            float start = races.RaceTime;
            while (races.State == RaceState.Running && races.RaceTime < start + 40f) yield return step;
            Result("Elimination: standing player", "warned, then out 6th at 40 s",
                $"warning '{warning}', place {races.PlayerPosition} at {F(races.Player.eliminatedAt, 0)} s",
                warning == "YOU ARE LAST!" && races.Player.eliminated && races.PlayerPosition == 6 && Mathf.Abs(races.Player.eliminatedAt - 40f) < 0.5f);
        }

        // ---------------------------------------------------------------- rules

        IEnumerator Rules()
        {
            menu.Drive();
            menu.StartRace(City, RaceMode.Race, Difficulty.Easy);
            while (races.State == RaceState.Countdown) yield return step;
            RaceRouteData route = races.Route;
            Racer player = races.Player;
            yield return Steps(1f);

            // Pause stops the race.
            menu.Open(MenuPage.Pause);
            yield return null;   // fixed steps already due this frame still run
            float time = races.RaceTime;
            Vector3 frozen = car.Body.position;
            yield return Real(1.5f);
            Result("Race: pause", "time and cars stop", $"{F(time, 2)} -> {F(races.RaceTime, 2)} s",
                races.RaceTime == time && car.Body.position == frozen);
            Result("Race: pause menu", "Resume, Restart race, Quit race", string.Join(", ", menu.Controls.Select(c => c.name)),
                menu.Controls.Any(c => c.name == "Restart race") && menu.Controls.Any(c => c.name == "Quit race"));
            menu.Drive();

            // Wrong way.
            car.Teleport(route.Point(player.s, 0f) + Vector3.up * 0.1f, Quaternion.LookRotation(-route.Direction(player.s)));
            for (int i = 0; i < 150; i++)
            {
                input.SetOverride(0.35f, 0f, 0f, false);
                yield return step;
            }
            Result("Race: wrong way", "warning shown", $"'{hud.Race.WarningText}'", hud.Race.WarningText == "WRONG WAY");

            // A short cut past checkpoints.
            float ahead = route.Wrap(player.s + 700f);
            car.Teleport(route.Point(ahead, 0f) + Vector3.up * 0.1f, Quaternion.LookRotation(route.Direction(ahead)));
            input.SetOverride(0f, 0f, 0f, true);
            float progress = player.progress;
            yield return Steps(2f);
            Result("Race: missed checkpoint", "warning, progress not jumped",
                $"'{hud.Race.WarningText}', progress {F(progress, 0)} -> {F(player.progress, 0)} m",
                player.missed && player.progress < progress + 60f);

            // Falling, then the reset key's action.
            car.Teleport(new Vector3(car.Body.position.x, -2.5f, car.Body.position.z), Quaternion.identity);
            yield return Steps(1f);
            float off = events.Map.OffRoad(car.Body.position);
            Result("Race: fall", "back on the route", $"height {F(car.Body.position.y)} m, off road {F(off)} m, at s {F(player.s, 0)}",
                car.Body.position.y > 0f && off <= 0f && Mathf.Abs(route.Delta(player.s, route.NearestAnywhere(car.Body.position, out _))) < 20f);
            float before = player.progress;
            car.ResetVehicle();
            yield return Steps(1f);
            Result("Race: reset", "upright, race goes on", $"state {races.State}, progress change {F(player.progress - before, 0)} m",
                races.State == RaceState.Running && Vector3.Dot(car.transform.up, Vector3.up) > 0.95f && Mathf.Abs(player.progress - before) < 10f);

            // Other events hide.
            Result("Race: other events hidden", "suspended, no labels", $"suspended {events.Suspended}, labels {hud.Markers.ShownLabels().Count()}",
                events.Suspended && !hud.Markers.ShownLabels().Any());

            races.Restart();
            Result("Race: restart", "countdown again from the grid", $"{races.State}, time {F(races.RaceTime, 2)}, place {races.PlayerPosition}",
                races.State == RaceState.Countdown && races.RaceTime == 0f && races.PlayerPosition == 6);
        }

        IEnumerator Leaks()
        {
            menu.Drive();
            long first = 0;
            int firstObjects = 0, firstMaterials = 0;
            for (int i = 0; i <= 5; i++)
            {
                menu.StartRace(City, RaceMode.Race, Difficulty.Normal);
                yield return Steps(5f);
                races.Restart();
                yield return Steps(4f);
                races.Quit();
                yield return step;
                yield return Resources.UnloadUnusedAssets();
                GC.Collect();
                yield return null;
                if (i != 0) continue;
                // The first cycle builds the pool; growth is measured from here.
                first = Profiler.GetTotalAllocatedMemoryLong();
                firstObjects = Resources.FindObjectsOfTypeAll<GameObject>().Length;
                firstMaterials = Resources.FindObjectsOfTypeAll<Material>().Length;
            }
            long grown = Profiler.GetTotalAllocatedMemoryLong() - first;
            int objects = Resources.FindObjectsOfTypeAll<GameObject>().Length - firstObjects;
            int materials = Resources.FindObjectsOfTypeAll<Material>().Length - firstMaterials;
            Result("Quit and restart 5 times", "no leftovers, memory growth < 30 MB",
                $"pool {races.PoolSize}, rivals out {Rivals()}, objects {objects:+#;-#;0}, materials {materials:+#;-#;0}, memory {F(grown / 1048576f)} MB, locked {input.Locked}",
                races.PoolSize == 5 && Rivals() == 0 && objects <= 5 && materials == 0 && grown < 30 * 1048576L && !input.Locked
                && car.Body.constraints == RigidbodyConstraints.None);
        }

        IEnumerator SaveFile()
        {
            yield return null;
            string path = TempSave("racesave");
            File.WriteAllText(path, "{\"version\":1,\"records\":[{\"id\":\"trap_west\",\"best\":201.5,\"stars\":2,\"splits\":[]}]," +
                                    "\"settings\":{\"masterVolume\":0.7,\"motionBlur\":false,\"cameraShake\":true,\"fullScreen\":true,\"mph\":true}}");
            var old = new SaveData(path);
            Result("Save: version 1 file", "loads unchanged",
                $"record {old.Get("trap_west")?.best}, volume {F(old.Settings.masterVolume)}, damaged {old.WasDamaged}",
                !old.WasDamaged && old.Get("trap_west")?.best == 201.5f && !old.Settings.motionBlur && old.GetRace("x") == null);
            bool a = old.SubmitRace("x", 3, 100f), b = old.SubmitRace("x", 4, 50f), c = old.SubmitRace("x", 3, 99f), d = old.SubmitRace("x", 1, 120f);
            var again = new SaveData(path);
            Result("Save: race results", "better place, then time; kept on reload",
                $"{a} {b} {c} {d}, best {again.GetRace("x")?.position} {again.GetRace("x")?.time}, version 3 {File.ReadAllText(path).Contains("\"version\": 3")}",
                a && !b && c && d && again.GetRace("x").position == 1 && again.Get("trap_west") != null && File.ReadAllText(path).Contains("\"version\": 3"));
            File.Delete(path);
        }

        // ---------------------------------------------------------------- pictures and frame rate

        IEnumerator Shot(string name)
        {
            yield return new WaitForEndOfFrame();
            Texture2D shot = ScreenCapture.CaptureScreenshotAsTexture();
            File.WriteAllBytes(Path.Combine(exports, name), shot.EncodeToPNG());
            Log($"  saved {name} {shot.width}x{shot.height}");
            Destroy(shot);
        }

        IEnumerator Screens()
        {
            PlayModeWindow.SetCustomRenderingResolution(1920, 1080, "Race tests 1080p");
            races.AutoDrive = true;
            menu.Open(MenuPage.Main);
            menu.Open(MenuPage.Races);
            yield return Real(1f);
            yield return Shot("race_menu.png");
            menu.Drive();
            Time.timeScale = 1f;
            menu.StartRace(City, RaceMode.Race, Difficulty.Normal);
            yield return Real(1.6f);
            yield return Shot("race_grid.png");
            while (races.RaceTime < 9f) yield return null;
            yield return Shot("race_city.png");
            menu.StartRace(Mountain, RaceMode.Race, Difficulty.Normal);
            while (races.State == RaceState.Countdown) yield return null;
            yield return Real(1f);
            races.Warp(900f);
            float at = races.RaceTime;
            while (races.RaceTime < at + 4f) yield return null;
            yield return Shot("race_mountain.png");
            bool ready = false;
            void Ready() => ready = true;
            races.ResultReady += Ready;
            Time.timeScale = Fast;
            menu.StartRace(City, RaceMode.Race, Difficulty.Easy);
            while (!ready && races.RaceTime < 400f) yield return null;
            races.ResultReady -= Ready;
            yield return Real(3f);
            yield return Shot("race_result.png");
            menu.Continue();
        }

        IEnumerator FrameRate()
        {
            PlayModeWindow.SetCustomRenderingResolution(1920, 1080, "Race tests 1080p");
            int vSync = QualitySettings.vSyncCount, target = Application.targetFrameRate;
            QualitySettings.vSyncCount = 0;
            Application.targetFrameRate = -1;
            Time.timeScale = 1f;
            // An unfocused Editor is throttled to about 10 FPS, so wait for it to come to the front.
            for (float until = Time.realtimeSinceStartup + 90f;
                 !UnityEditorInternal.InternalEditorUtility.isApplicationActive && Time.realtimeSinceStartup < until;)
                yield return null;
            races.AutoDrive = true;
            menu.Drive();
            menu.StartRace(City, RaceMode.Race, Difficulty.Normal);
            yield return Measure("6 cars on the grid", 2.5f);
            while (races.State == RaceState.Countdown) yield return null;
            yield return Measure("6 cars in the city", 8f);
            menu.StartRace(Loop, RaceMode.Race, Difficulty.Normal);
            while (races.State == RaceState.Countdown) yield return null;
            yield return Real(1f);
            races.Warp(1500f);   // on to the coastal highway
            yield return Real(1f);
            yield return Measure("6 cars on the highway", 8f);
            QualitySettings.vSyncCount = vSync;
            Application.targetFrameRate = target;
        }

        IEnumerator Measure(string where, float length)
        {
            yield return null;
            yield return null;
            float seconds = 0f, worst = 0f;
            int frames = 0;
            bool focused = true;
            while (seconds < length)
            {
                yield return null;
                frames++;
                seconds += Time.unscaledDeltaTime;
                worst = Mathf.Max(worst, Time.unscaledDeltaTime);
                focused &= UnityEditorInternal.InternalEditorUtility.isApplicationActive;
            }
            float fps = frames / seconds;
            string measured = $"{F(fps)} FPS average, worst frame {F(worst * 1000f)} ms, {Screen.width}x{Screen.height}";
            if (focused) Result($"Frame rate, {where}", $">= {TargetFps} FPS", measured, fps >= TargetFps && Screen.width == 1920);
            else rows.Add($"Frame rate, {where} | >= {TargetFps} FPS | NOT TESTED (editor lost focus; {measured}) | -");
        }
    }
}
#endif

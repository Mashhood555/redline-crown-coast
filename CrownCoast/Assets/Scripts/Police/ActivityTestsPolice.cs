#if UNITY_EDITOR
using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using Redline.Police;
using Redline.Racing;
using Redline.UI;
using UnityEditor;
using UnityEngine;
using UnityEngine.Profiling;

namespace Redline.Events
{
    public partial class ActivityTestRunner
    {
        const int Loop = 0, City = 1, Mountain = 2;
        PoliceManager police;
        int nanCount;

        void FindPolice(GameObject root)
        {
            if (police == null) police = root.GetComponentInChildren<PoliceManager>();
        }

        void QuitPolice()
        {
            police.QuitChase();
            police.PatrolsOff = false;
        }

        IEnumerator PoliceSections()
        {
            if (Wants("chase")) yield return Guard("Police chase", ChaseTests());
            if (Wants("escape")) yield return Guard("Escape attempts", EscapeTests());
            if (Wants("race")) yield return Guard("Police races", PoliceRaces());
            if (Wants("leak")) yield return Guard("Quit and restart", Leaks());
            if (Wants("shots")) yield return Guard("Police screens", PoliceScreens());
            if (Wants("fps")) yield return Guard("Frame rate", FrameRate());
        }

        void CheckNaN()
        {
            foreach (PoliceCar p in police.Cars)
            {
                if (!p.gameObject.activeSelf) continue;
                Vector3 a = p.car.Body.position, v = p.car.Body.linearVelocity;
                if (float.IsNaN(a.x + a.y + a.z + v.x + v.y + v.z) || float.IsInfinity(v.sqrMagnitude)) nanCount++;
            }
            Vector3 q = car.Body.position;
            if (float.IsNaN(q.x + q.y + q.z)) nanCount++;
        }

        void PlaceCar(Vector3 at, Vector3 forward) =>
            car.Teleport(at + Vector3.up * 0.1f, Quaternion.LookRotation(new Vector3(forward.x, 0f, forward.z)));

        /// <summary>Drives the player along a route for a while, at most topSpeed, taking corners at sensible speeds.</summary>
        IEnumerator RouteDrive(RaceRouteData route, float topSpeed, float seconds, Func<bool> until = null)
        {
            float[] limit = Limits(route, topSpeed, 8f);
            float s = route.NearestAnywhere(car.Body.position, out _), stuck = 0f;
            for (float t = 0f; t < seconds && (until == null || !until()); t += Time.fixedDeltaTime)
            {
                s = route.Nearest(car.Body.position, s, 30f, out float lateral);
                float lookahead = Mathf.Clamp(5f + 0.35f * car.Speed, 8f, 34f);
                float steer = SteerToward(route.Point(s + lookahead, route.LineAt(s + lookahead)), lookahead);
                float target = limit[route.Index(Mathf.FloorToInt(route.Wrap(s + car.Speed * 0.3f) / route.spacing))];
                float over = car.ForwardSpeed - target;
                float brake = over > 0.6f && car.ForwardSpeed > 3f ? Mathf.Clamp01((over - 0.3f) * 0.3f) : 0f;
                input.SetOverride(brake > 0f ? 0f : Mathf.Clamp01(-over * 0.4f + 0.15f), brake, steer, false);
                yield return step;
                CheckNaN();
                stuck = car.Speed > 1.5f ? 0f : stuck + Time.fixedDeltaTime;
                if (stuck > 2.5f && car.Speed < 1.5f)
                {
                    for (float back = 0f; back < 1.2f; back += Time.fixedDeltaTime)
                    { input.SetOverride(0f, 0.8f, -steer, false); yield return step; t += Time.fixedDeltaTime; }
                    stuck = 0f;
                }
            }
        }

        IEnumerator UntilResult(float seconds)
        {
            for (float until = Time.realtimeSinceStartup + seconds;
                 menu.Page != MenuPage.ChaseResult && Time.realtimeSinceStartup < until;)
                yield return step;
        }

        // ---------------------------------------------------------------- chase

        IEnumerator ChaseTests()
        {
            events.UseRecords(TempSave("activity"));
            nanCount = 0;
            menu.Drive();
            RoadMap map = events.Map;

            // Patrols drive calmly.
            PlaceCar(map.At(400f), map.Direction(400f));
            input.SetOverride(0f, 0f, 0f, true);
            yield return Steps(3f);
            int patrols = police.Out;
            var start = police.Cars.Take(2).Select(p => p.car.Body.position).ToArray();
            float fastest = 0f, offRoad = 0f;
            var driven = new float[2];
            for (float t = 0f; t < 20f; t += Time.fixedDeltaTime)
            {
                yield return step;
                CheckNaN();
                for (int i = 0; i < 2; i++) driven[i] += police.Cars[i].car.Speed * Time.fixedDeltaTime;
                foreach (PoliceCar p in police.Cars.Take(2))
                    if (p.gameObject.activeSelf && t > 3f)
                    {
                        fastest = Mathf.Max(fastest, p.car.SpeedKmh);
                        offRoad = Mathf.Max(offRoad, map.OffRoad(p.car.Body.position));
                    }
            }
            float moved = Enumerable.Range(0, 2).Min(i => Vector3.Distance(start[i], police.Cars[i].car.Body.position));
            Result("Patrols: 2 drive the roads calmly", "2 out, moving, <= 70 km/h, on the road",
                $"{patrols} out, least driven {F(driven.Min(), 0)} m in 20 s ({F(moved, 0)} m from the start), fastest {F(fastest, 0)} km/h, furthest off road {F(offRoad)} m, state {police.State}",
                patrols == 2 && driven.Min() > 100f && fastest <= 70f && offRoad < 3f && police.State == ChaseState.None);

            // Passing slowly does nothing; passing fast starts a chase.
            float s = 560f;
            police.PlacePatrol(0, map.At(s) + Right(map, s) * 4f, map.Direction(s));
            // The other patrol well out of the way of the run-up.
            police.PlacePatrol(1, map.At(s + 2000f), map.Direction(s + 2000f));
            PlaceCar(map.At(s - 15f) - Right(map, s) * 3f, map.Direction(s));
            input.SetOverride(0f, 0f, 0f, true);
            yield return Steps(1f);
            Result("Chase: parked beside a patrol", "no chase", police.State.ToString(), police.State == ChaseState.None);
            PlaceCar(map.At(s - 420f) - Right(map, s - 420f) * 3f, map.Direction(s - 420f));
            float at = 0f, distance = 0f;
            for (float t = 0f; t < 25f && police.State == ChaseState.None; t += Time.fixedDeltaTime)
            {
                float here = map.Nearest(car.Body.position, s - 420f + distance, 25f);
                distance = here - (s - 420f);
                float look = Mathf.Clamp(5f + 0.35f * car.Speed, 8f, 34f);
                input.SetOverride(1f, 0f, SteerToward(map.At(here + look) - Right(map, here + look) * 3f, look), false);
                police.PlacePatrolHold(0);
                police.PlacePatrolHold(1);
                yield return step;
                at = car.SpeedKmh;
            }
            float gap = Vector3.Distance(car.Body.position, police.Cars[0].car.Body.position);
            Result("Chase: starts by passing a patrol above 160 km/h", "chasing, within 60 m",
                $"state {police.State} at {F(at, 0)} km/h, {F(gap, 0)} m, siren {police.Cars[0].SirenPlaying}, suspended {events.Suspended}",
                police.State == ChaseState.Chasing && at > 160f && gap < 62f);
            yield return Steps(1f);
            Result("Chase: lights, siren, HUD and minimap", "on",
                $"lit {police.Cars[0].Lit}, siren {police.Cars[0].SirenPlaying}, HUD {hud.Chase.Visible}, dots {hud.Minimap.PoliceShown}",
                police.Cars[0].Lit > 0 && police.Cars[0].SirenPlaying && hud.Chase.Visible && hud.Minimap.PoliceShown >= 1);
            police.QuitChase();

            // Hitting one.
            yield return Steps(0.5f);
            police.PlacePatrol(0, map.At(s), map.Direction(s));
            PlaceCar(map.At(s - 14f), map.Direction(s));
            for (float t = 0f; t < 6f && police.State == ChaseState.None; t += Time.fixedDeltaTime)
            {
                input.SetOverride(0.5f, 0f, 0f, false);
                yield return step;
            }
            Result("Chase: starts by hitting a patrol", "chasing", $"{police.State} at {F(car.SpeedKmh, 0)} km/h", police.State == ChaseState.Chasing);
            police.QuitChase();

            // From the menu; heat rises 1, 2, 3 with 1, 2 and 4 cars.
            var cityRoute = races.Routes[City];
            PlaceCar(cityRoute.At(100f), cityRoute.Direction(100f));
            menu.Open(MenuPage.Main);
            yield return null;
            var button = menu.Controls.FirstOrDefault(c => c.name == "Police Chase");
            if (button != null) button.GetComponent<UnityEngine.UI.Button>().onClick.Invoke();
            yield return step;
            float first = Vector3.Distance(police.Cars[0].car.Body.position, car.Body.position);
            Result("Chase: starts from the main menu", "chasing at once, one car behind",
                $"{police.State}, heat {police.Heat}, {police.Out} car, {F(first, 0)} m away",
                button != null && police.State == ChaseState.Chasing && police.Heat == 1 && police.Out == 1 && first < 80f);

            var seen = new int[4];
            var cameAt = new float[4];
            int sirens = 0, nearSpawns = 0, seenSpawns = 0;
            var was = new bool[police.Cars.Count];
            was[0] = true;
            bool blocked = false;
            float gapSeen = 0f, clear = 0f, blockWidth = 0f;
            yield return RouteDrive(cityRoute, 26f, 100f, () =>
            {
                int heat = police.Heat;
                if (heat < 1 || heat > 3) return true;
                if (cameAt[heat] == 0f) cameAt[heat] = police.ChaseTime;
                seen[heat] = Mathf.Max(seen[heat], police.Cars.Take(4).Count(p => p.gameObject.activeSelf));
                sirens = Mathf.Max(sirens, police.Cars.Count(p => p.gameObject.activeSelf && p.SirenPlaying));
                for (int i = 1; i < police.Cars.Count; i++)
                {
                    bool on = police.Cars[i].gameObject.activeSelf;
                    if (on && !was[i])
                    {
                        Vector3 p = police.Cars[i].car.Body.position;
                        if (Vector3.Distance(p, car.Body.position) < (i < 4 ? 195f : 118f)) nearSpawns++;
                        if (police.InView(p)) seenSpawns++;
                    }
                    was[i] = on;
                }
                if (police.RoadblockUp && !blocked)
                {
                    blocked = true;
                    gapSeen = police.RoadblockGap;
                    blockWidth = police.RoadblockWidth;
                    clear = WidestGap();
                }
                return police.State != ChaseState.Chasing;
            });
            Result("Chase: heat 1, 2, 3 with 1, 2 and 4 cars", "rises with time",
                $"cars {seen[1]}/{seen[2]}/{seen[3]}, heat 2 at {F(cameAt[2], 0)} s, heat 3 at {F(cameAt[3], 0)} s, state {police.State}",
                seen[1] == 1 && seen[2] == 2 && seen[3] == 4);
            Result("Chase: at most 2 sirens", "<= 2", $"{sirens}", sirens >= 1 && sirens <= 2);
            Result("Chase: new police appear far off and out of view", "no near or visible spawns",
                $"near {nearSpawns}, in view {seenSpawns}", nearSpawns == 0 && seenSpawns == 0);
            Result("Chase: a roadblock comes at heat 3", "placed, gap >= 5 m",
                blocked ? $"road {F(blockWidth)} m, planned gap {F(gapSeen)} m, measured {F(clear)} m" : "none in 100 s of driving",
                blocked && clear >= PoliceManager.MinGap);

            // The gap on every width of road.
            police.QuitChase();
            police.PatrolsOff = true;
            var gaps = new List<string>();
            bool all = true;
            foreach (float width in new[] { 12f, 13f, 16f })
            {
                RoadMap.Road road = map.roads.First(r => Mathf.Approximately(r.width, width));
                int mid = road.points.Length / 2;
                Vector3 forward = road.points[mid + 1] - road.points[mid];
                police.PlaceRoadblock(road.points[mid], forward, width);
                yield return Steps(2f);
                float g = WidestGap();
                int blocking = police.Cars.Skip(4).Count(p => p.gameObject.activeSelf);
                all &= g >= PoliceManager.MinGap && blocking > 0 && g < width - 4f;
                gaps.Add($"{width:F0} m road: {blocking} car(s), {F(g)} m clear");
                police.Clear();
            }
            police.PatrolsOff = false;
            Result("Roadblock gap on each road width", ">= 5 m clear", string.Join(", ", gaps), all);

            // Busted: stand still with police about.
            menu.StartChase();
            input.SetOverride(0f, 0f, 0f, true);
            float early = 0f;
            for (float t = 0f; t < 45f && police.State == ChaseState.Chasing; t += Time.fixedDeltaTime)
            {
                yield return step;
                CheckNaN();
                if (police.BustProgress > 0.4f && early == 0f)
                {
                    early = police.BustProgress;
                    car.ResetVehicle();             // must not end the chase
                }
            }
            Result("Chase: reset does not end it", "still chasing after reset", $"reset at bar {F(early, 2)}, ended {police.State}, escaped {police.Escaped}",
                early > 0f && police.State == ChaseState.Ended && !police.Escaped);
            float time = police.ChaseTime;
            Result("Chase: busted", "under 10 km/h, police within 8 m for 4 s", $"busted after {F(time)} s, {police.Points} pts",
                police.State == ChaseState.Ended && !police.Escaped && police.Points > 0);
            yield return UntilResult(10f);
            SaveData.Record record = new SaveData(events.Records.Path).Get(PoliceManager.RecordId);
            Result("Chase: result screen and best saved", "page, Retry, Continue, record",
                $"page {menu.Page}, {string.Join(", ", menu.Controls.Select(c => c.name))}, saved {record?.best}",
                menu.Page == MenuPage.ChaseResult && menu.Controls.Count == 2 && record != null && record.best >= police.Points);
            menu.Controls[1].GetComponent<UnityEngine.UI.Button>().onClick.Invoke();
            yield return Steps(0.5f);
            Result("Chase: Continue", "free roam, patrols back later", $"state {police.State}, suspended {events.Suspended}",
                police.State == ChaseState.None && !events.Suspended && !input.Locked);

            // Escape: lose them by distance. Falling must not end it either.
            PlaceCar(map.At(1000f), map.Direction(1000f));
            menu.StartChase();
            yield return Steps(1f);
            car.Teleport(new Vector3(car.Body.position.x, -4f, car.Body.position.z), Quaternion.identity);
            yield return Steps(1f);
            Result("Chase: fall", "back on a road, still chasing", $"height {F(car.Body.position.y)} m, {police.State}",
                car.Body.position.y > 0f && police.State == ChaseState.Chasing);
            // A new chase, so that the escape timer starts from nothing when the car is moved far away.
            menu.StartChase();
            float ran = 0f, shownEscape = 0f;
            PlaceCar(map.At(4781f), map.Direction(4781f));
            input.SetOverride(0f, 0f, 0f, true);
            while (ran < 30f && police.State == ChaseState.Chasing)
            {
                yield return step;
                ran += Time.fixedDeltaTime;
                shownEscape = Mathf.Max(shownEscape, police.EscapeProgress);
            }
            Result("Chase: escaped", "over 200 m and out of sight for 10 s", $"{police.State}, escaped {police.Escaped} after {F(ran)} s",
                police.State == ChaseState.Ended && police.Escaped && ran >= 9.5f);
            yield return UntilResult(10f);
            police.QuitChase();
            menu.Drive();

            // No police where they do not belong.
            menu.StartRace(City, RaceMode.Race, Difficulty.Normal);
            yield return Steps(2f);
            int inRace = police.Out;
            races.Quit();
            events.Begin(events.Sprints[0]);
            yield return Steps(2f);
            int inSprint = police.Out;
            events.Quit();
            menu.StartDrift(0, DriftKind.Tandem, Difficulty.Normal);
            yield return Steps(2f);
            int inDrift = police.Out;
            drift.Quit();
            Result("No police in a race without them, a sprint or a drift event", "0 cars",
                $"race {inRace}, sprint {inSprint}, drift {inDrift}", inRace == 0 && inSprint == 0 && inDrift == 0);
            Result("Chase: no NaN", "0", nanCount.ToString(), nanCount == 0);
        }

        static Vector3 Right(RoadMap map, float s)
        {
            Vector3 f = map.Direction(s);
            return new Vector3(f.z, 0f, -f.x);
        }

        /// <summary>The widest strip of asphalt no roadblock car's colliders reach into, measured across the road.</summary>
        float WidestGap()
        {
            Physics.SyncTransforms();
            Vector3 right = new Vector3(police.RoadblockForward.z, 0f, -police.RoadblockForward.x);
            float half = police.RoadblockWidth * 0.5f;
            var spans = new List<Vector2>();
            foreach (PoliceCar p in police.Cars.Skip(4))
            {
                if (!p.gameObject.activeSelf) continue;
                float min = float.MaxValue, max = float.MinValue;
                foreach (Collider c in p.GetComponentsInChildren<Collider>())
                {
                    if (c is WheelCollider || c.isTrigger) continue;
                    Bounds b = c.bounds;
                    float centre = Vector3.Dot(b.center - police.RoadblockAt, right);
                    float reach = Mathf.Abs(right.x) * b.extents.x + Mathf.Abs(right.z) * b.extents.z;
                    min = Mathf.Min(min, centre - reach);
                    max = Mathf.Max(max, centre + reach);
                }
                spans.Add(new Vector2(min, max));
            }
            float widest = 0f, from = -half;
            foreach (Vector2 span in spans.OrderBy(v => v.x))
            {
                widest = Mathf.Max(widest, span.x - from);
                from = Mathf.Max(from, span.y);
            }
            return Mathf.Max(widest, half - from);
        }

        // ---------------------------------------------------------------- escape

        IEnumerator EscapeTests()
        {
            events.UseRecords(TempSave("activity"));
            nanCount = 0;
            RaceRouteData loop = races.Routes[Loop];
            float[] from = { 300f, 1800f, 3600f, 5400f, 7000f };
            for (int i = 0; i < from.Length; i++)
            {
                menu.Drive();
                PlaceCar(loop.At(from[i]), loop.Direction(from[i]));
                menu.StartChase();
                int heat = 1, hits = 0;
                float closest = float.MaxValue, furthest = 0f;
                yield return RouteDrive(loop, 70f, 150f, () =>
                {
                    if (police.State != ChaseState.Chasing) return true;
                    heat = Mathf.Max(heat, police.Heat);
                    hits = police.PoliceHits;
                    float d = police.Cars.Where(p => p.gameObject.activeSelf)
                        .Min(p => Vector3.Distance(p.car.Body.position, car.Body.position));
                    if (police.ChaseTime > 8f) closest = Mathf.Min(closest, d);
                    furthest = Mathf.Max(furthest, d);
                    return false;
                });
                string outcome = police.State == ChaseState.Chasing ? "still chased" : police.Escaped ? "ESCAPED" : "BUSTED";
                Log($"  ESCAPE {i + 1} from s {from[i]}: {outcome} after {T(police.ChaseTime)}, heat {heat}, police hit {hits}, " +
                    $"nearest police {F(closest, 0)}-{F(furthest, 0)} m, {police.Points} pts");
                rows.Add($"Escape attempt {i + 1} | reported | {outcome} after {T(police.ChaseTime)}, heat {heat} | -");
                police.QuitChase();
                input.ClearOverride();
            }
            Result("Escape runs: no NaN", "0", nanCount.ToString(), nanCount == 0);
        }

        // ---------------------------------------------------------------- races with police

        IEnumerator PoliceRaces()
        {
            nanCount = 0;
            for (int route = 0; route < 3; route++)
            {
                // The autopilot's time without police, to compare with.
                events.UseRecords(TempSave("activity"));
                races.AutoDrive = true;
                menu.Drive();
                menu.StartRace(route, RaceMode.Race, Difficulty.Normal);
                float cap = races.Route.TotalDistance / 15f + 60f;
                while (races.RaceTime < cap && !races.Player.finished) yield return step;
                float alone = races.Player.finished ? races.Player.finishTime : 0f;
                races.Quit();
                yield return Steps(0.5f);

                events.UseRecords(TempSave("activity"));
                menu.Drive();
                menu.StartRace(route, RaceMode.Race, Difficulty.Normal, true);
                var progress = new float[6];
                var still = new float[6];
                var worst = new float[6];
                float joined = -1f, limit = races.Route.TotalDistance / 15f + 60f, policeStuck = 0f;
                int police2 = 0, ticks = 0;
                float close = 0f, nearest = float.MaxValue;     // police work on the racers
                var streak = new float[police.Cars.Count, 6];   // one police car within 10 m of one racer, in a row
                float longest = 0f;
                string longestWho = "nobody";
                while (races.RaceTime < limit && races.Racers.Any(r => !r.finished))
                {
                    yield return step;
                    CheckNaN();
                    if (police.RaceCarsOut && joined < 0f) joined = races.RaceTime;
                    police2 = Mathf.Max(police2, police.Out);
                    if (++ticks % 25 != 0 || races.State == RaceState.Countdown) continue;
                    for (int i = 0; i < races.Racers.Count; i++)
                    {
                        Racer r = races.Racers[i];
                        if (r.finished) continue;
                        if (r.progress > progress[i] + 3f) { progress[i] = r.progress; still[i] = 0f; }
                        else still[i] += 25f * Time.fixedDeltaTime;
                        worst[i] = Mathf.Max(worst[i], still[i]);
                    }
                    bool near = false;
                    for (int k = 0; k < police.Cars.Count; k++)
                    {
                        PoliceCar p = police.Cars[k];
                        if (!p.gameObject.activeSelf) continue;
                        for (int j = 0; j < races.Racers.Count; j++)
                        {
                            Racer r = races.Racers[j];
                            bool on = !r.finished && Vector3.Distance(p.car.Body.position, r.car.Body.position) < 10f;
                            streak[k, j] = on ? streak[k, j] + 25f * Time.fixedDeltaTime : 0f;
                            if (streak[k, j] > longest) { longest = streak[k, j]; longestWho = $"{p.name} on {r.name}"; }
                        }
                        policeStuck = Mathf.Max(policeStuck, p.driver.Stuck);
                        foreach (Racer r in races.Racers)
                        {
                            if (r.finished) continue;
                            float d = Vector3.Distance(p.car.Body.position, r.car.Body.position);
                            nearest = Mathf.Min(nearest, d);
                            near |= d < 10f;
                        }
                    }
                    if (near) close += 25f * Time.fixedDeltaTime;
                }
                string title = $"Police race {races.Route.title}";
                Log($"  {title}: " + string.Join(", ", races.Racers.Select((r, i) =>
                    $"{r.name} {(r.finished ? T(r.finishTime) : $"DNF at {F(r.progress, 0)} m")} (stuck {F(worst[i])} s, resets {(r.driver != null ? r.driver.Resets : 0)})")));
                Result($"{title}: police reach the racers", "within 10 m for 5 s or more",
                    $"{F(close)} s within 10 m, closest {F(nearest)} m", close >= 5f);
                Result($"{title}: no police car stays on one racer", "10 s in a row at most",
                    $"longest {F(longest)} s ({longestWho})", longest <= 10f);
                float with25 = races.Player.finished ? races.Player.finishTime : 0f;
                Result($"{title}: autopilot time with police", "at most 25 % slower than without",
                    $"without {T(alone)}, with {T(with25)}" + (alone > 0f && with25 > 0f ? $", {F((with25 / alone - 1f) * 100f)} % slower" : ", did not finish"),
                    alone > 0f && with25 > 0f && with25 <= alone * 1.25f);
                Result($"{title}: police join", "2 cars after about 25 s", $"{police2} cars at {F(joined)} s",
                    police2 == 2 && joined >= 25f && joined < 32f);
                Result($"{title}: all rivals finish", "5 of 5 (and the autopilot)",
                    $"{races.Racers.Count(r => !r.isPlayer && r.finished)}/5, player {races.Player.finished}",
                    races.Racers.Where(r => !r.isPlayer).All(r => r.finished) && races.Player.finished);
                Result($"{title}: no car stays stuck", "no standstill over 20 s",
                    $"worst racer {F(worst.Max())} s, worst police {F(policeStuck)} s", worst.Max() <= 20f && policeStuck <= 20f);
                for (float until = Time.realtimeSinceStartup + 15f; menu.Page != MenuPage.Result && Time.realtimeSinceStartup < until;)
                    yield return step;
                SaveData saved = events.Records;
                bool with = saved.GetRace(RaceManager.RecordId(races.Route, RaceMode.Race, Difficulty.Normal, true)) != null;
                bool without = saved.GetRace(RaceManager.RecordId(races.Route, RaceMode.Race, Difficulty.Normal)) != null;
                Result($"{title}: result saved separately", "police record only", $"police {with}, plain {without}", with && !without);
                menu.Continue();
                yield return Steps(0.5f);
                Result($"{title}: Continue", "no police left in the race", $"state {races.State}, cars near {police.Cars.Count(p => p.gameObject.activeSelf && p.Lit > 0)}",
                    races.State == RaceState.Idle && !police.RaceCarsOut);
                races.AutoDrive = false;
                input.ClearOverride();
            }
            Result("Police races: no NaN", "0", nanCount.ToString(), nanCount == 0);
        }

        // ---------------------------------------------------------------- leaks

        IEnumerator Leaks()
        {
            menu.Drive();
            long first = 0;
            int firstObjects = 0, firstMaterials = 0;
            for (int i = 0; i <= 5; i++)
            {
                menu.StartChase();
                police.SkipToHeat(3);
                yield return Steps(8f);
                menu.StartChase();              // restart
                yield return Steps(3f);
                police.QuitChase();
                menu.StartRace(City, RaceMode.Race, Difficulty.Normal, true);
                yield return Steps(32f);
                races.Restart();
                yield return Steps(32f);
                races.Quit();
                menu.StartDrift(0, DriftKind.Battle, Difficulty.Normal);
                yield return Steps(4f);
                drift.Restart();
                yield return Steps(1f);
                drift.Quit();
                yield return step;
                yield return Resources.UnloadUnusedAssets();
                GC.Collect();
                yield return null;
                if (i != 0) continue;
                // The first cycle builds the pools; growth is measured from here.
                first = Profiler.GetTotalAllocatedMemoryLong();
                firstObjects = Resources.FindObjectsOfTypeAll<GameObject>().Length;
                firstMaterials = Resources.FindObjectsOfTypeAll<Material>().Length;
            }
            long grown = Profiler.GetTotalAllocatedMemoryLong() - first;
            int objects = Resources.FindObjectsOfTypeAll<GameObject>().Length - firstObjects;
            int materials = Resources.FindObjectsOfTypeAll<Material>().Length - firstMaterials;
            int police3 = police.Cars.Count(p => p.gameObject.activeSelf && (p.Lit > 0 || police.State != ChaseState.None));
            Result("Quit and restart 5 times", "no leftovers, memory growth < 30 MB",
                $"rival pool {races.PoolSize}, police objects {police.transform.childCount}, lit police {police3}, objects {objects:+#;-#;0}, " +
                $"materials {materials:+#;-#;0}, memory {F(grown / 1048576f)} MB, locked {input.Locked}, suspended {events.Suspended}",
                police.transform.childCount == 6 && police3 == 0 && objects <= 5 && materials <= 0 && grown < 30 * 1048576L
                && !input.Locked && !events.Suspended && car.Body.constraints == RigidbodyConstraints.None);
        }

        // ---------------------------------------------------------------- pictures and frame rate

        IEnumerator PoliceScreens()
        {
            PlayModeWindow.SetCustomRenderingResolution(1920, 1080, "Activity tests 1080p");
            events.UseRecords(TempSave("activity"));
            Time.timeScale = 1f;
            RaceRouteData cityRoute = races.Routes[City];
            menu.Drive();
            PlaceCar(cityRoute.At(60f), cityRoute.Direction(60f));
            menu.StartChase();
            police.SkipToHeat(3);
            yield return RouteDrive(cityRoute, 18f, 14f);
            // Two police cars just ahead, so that the picture shows them.
            float s = cityRoute.NearestAnywhere(car.Body.position, out _);
            PlaceCar(cityRoute.At(s), cityRoute.Direction(s));
            police.Cars[0].car.Teleport(cityRoute.Point(s + 11f, -2.8f) + Vector3.up * 0.2f, Quaternion.LookRotation(cityRoute.Direction(s + 11f)));
            yield return Steps(0.4f);
            yield return Shot("police_chase.png");

            police.Clear();
            police.PatrolsOff = true;
            RoadMap map = events.Map;
            police.PlaceRoadblock(map.At(600f), map.Direction(600f), map.Loop.width);
            PlaceCar(map.At(575f), map.Direction(575f));
            input.SetOverride(0f, 0f, 0f, true);
            yield return Real(2f);
            yield return Shot("police_roadblock.png");
            police.Clear();
            police.PatrolsOff = false;

            races.AutoDrive = true;
            Time.timeScale = Fast;
            menu.StartRace(City, RaceMode.Race, Difficulty.Normal, true);
            float near = 0f;
            while (races.RaceTime < 90f && near == 0f)
            {
                yield return step;
                if (races.RaceTime < 31f) continue;
                foreach (PoliceCar p in police.Cars)
                {
                    Vector3 local = car.transform.InverseTransformPoint(p.car.Body.position);
                    if (p.gameObject.activeSelf && local.z > 5f && local.z < 25f && Mathf.Abs(local.x) < 6f) near = local.z;
                }
            }
            Time.timeScale = 0.05f;
            yield return Real(0.5f);
            yield return Shot("police_race.png");
            if (near == 0f) Log("  police_race.png: no police came in front of the camera within 90 s");
            Time.timeScale = Fast;
            races.Quit();

            // Rival wheels from where the middle level of detail is used.
            menu.StartRace(City, RaceMode.Race, Difficulty.Normal);
            yield return Steps(0.5f);
            var follow = Camera.main.GetComponent<Redline.Vehicle.VehicleCamera>();
            follow.enabled = false;
            Transform rival = races.Racers[0].car.transform;
            Camera.main.transform.position = rival.position + rival.right * -9f + Vector3.up * 1.3f;
            Camera.main.transform.LookAt(rival.position + Vector3.up * 0.5f);
            Camera.main.fieldOfView = 40f;
            var group = rival.GetComponent<LODGroup>();
            group.ForceLOD(1);
            yield return Real(1f);
            yield return Shot("rival_wheels.png");
            group.ForceLOD(-1);
            follow.enabled = true;
            races.Quit();
        }

        IEnumerator FrameRate()
        {
            PlayModeWindow.SetCustomRenderingResolution(1920, 1080, "Activity tests 1080p");
            events.UseRecords(TempSave("activity"));
            events.Records.Settings.cap60 = false;   // measure without the 60 FPS cap
            int vSync = QualitySettings.vSyncCount, target = Application.targetFrameRate;
            QualitySettings.vSyncCount = 0;
            Application.targetFrameRate = -1;
            Time.timeScale = 1f;
            // An unfocused Editor is throttled to about 10 FPS, so wait for it to come to the front.
            for (float until = Time.realtimeSinceStartup + 90f;
                 !UnityEditorInternal.InternalEditorUtility.isApplicationActive && Time.realtimeSinceStartup < until;)
                yield return null;

            RaceRouteData cityRoute = races.Routes[City];
            menu.Drive();
            PlaceCar(cityRoute.At(60f), cityRoute.Direction(60f));
            menu.StartChase();
            police.SkipToHeat(3);
            yield return RouteDrive(cityRoute, 22f, 12f);
            int cars = police.Out;
            yield return MeasureWhileDriving($"heat 3 in the city ({cars} police cars out)", cityRoute, 8f);
            police.QuitChase();

            races.AutoDrive = true;
            menu.StartRace(City, RaceMode.Race, Difficulty.Normal, true);
            yield return MeasureFps("police race, 6 cars on the grid", 2.5f);
            Time.timeScale = Fast;
            while (races.RaceTime < 27f) yield return step;
            Time.timeScale = 1f;
            yield return MeasureFps($"police race in the city ({police.Out} police)", 8f);
            menu.StartRace(Loop, RaceMode.Race, Difficulty.Normal, true);
            Time.timeScale = Fast;
            while (races.State == RaceState.Countdown) yield return step;
            races.Warp(1500f);      // on to the coastal highway
            while (races.RaceTime < 27f) yield return step;
            Time.timeScale = 1f;
            yield return MeasureFps($"police race on the highway ({police.Out} police)", 8f);
            races.Quit();
            QualitySettings.vSyncCount = vSync;
            Application.targetFrameRate = target;
        }

        IEnumerator MeasureWhileDriving(string where, RaceRouteData route, float length)
        {
            Coroutine driving = StartCoroutine(RouteDrive(route, 22f, length + 3f));
            yield return MeasureFps(where, length);
            StopCoroutine(driving);
        }

        IEnumerator MeasureFps(string where, float length)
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

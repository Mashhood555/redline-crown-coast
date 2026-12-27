#if UNITY_EDITOR
using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using Redline.Vehicle;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace Redline.World
{
    /// <summary>
    /// Editor-only world tests, started from REDLINE/Run World Tests. Created at run time (nothing is saved in the
    /// scene), writes ../SourceAssets/Exports/world_tests.txt and leaves Play Mode.
    /// </summary>
    public class WorldTestRunner : MonoBehaviour
    {
        const float FastTimeScale = 4f;   // fixedDeltaTime is unchanged, so the physics is identical
        const float WheelBase = 2.7f;

        /// <summary>Counts body collisions; WheelColliders never raise these.</summary>
        class CollisionCounter : MonoBehaviour
        {
            public int Count;
            public string Last = "";
            void OnCollisionEnter(Collision c) { Count++; Last = c.collider.name + " at " + transform.position.ToString("F0"); }
        }

        /// <summary>A centreline with distances, for placing and steering the car.</summary>
        class Line
        {
            public readonly Vector3[] P;
            public readonly float[] D;
            public readonly bool Closed;
            public readonly float Length;

            public Line(WorldLayout layout, int road)
            {
                WorldLayout.Road r = layout.roads[road];
                Closed = r.closed;
                int n = r.P.Length + (Closed ? 1 : 0);
                P = new Vector3[n];
                D = new float[n];
                for (int i = 0; i < n; i++)
                {
                    Vector3 p = r.P[i % r.P.Length];
                    P[i] = new Vector3(p.x, layout.SurfaceHeight(road, p, p.y), p.z);
                    if (i > 0) D[i] = D[i - 1] + WorldLayout.Flat(P[i - 1], P[i]);
                }
                Length = D[n - 1];
            }

            /// <summary>Open roads carry on straight past their ends, so a car can be driven across a junction.</summary>
            public Vector3 At(float d)
            {
                if (Closed) d = Mathf.Repeat(d, Length);
                else if (d < 0f) return P[0] + (P[0] - P[1]).normalized * -d;
                else if (d > Length) return P[P.Length - 1] + (P[P.Length - 1] - P[P.Length - 2]).normalized * (d - Length);
                int i = Array.BinarySearch(D, d);
                if (i < 0) i = ~i - 1;
                i = Mathf.Clamp(i, 0, P.Length - 2);
                return Vector3.Lerp(P[i], P[i + 1], Mathf.InverseLerp(D[i], D[i + 1], d));
            }

            public Vector3 Direction(float d) => (At(d + 2f) - At(d - 2f)).normalized;

            /// <summary>Distance along the line of the point closest to q, searched near a previous value.</summary>
            public float Nearest(Vector3 q, float around, float window)
            {
                float best = around, bestSq = float.MaxValue;
                for (float s = around - window; s <= around + window; s += 0.5f)
                {
                    Vector3 p = At(s);
                    float sq = (p.x - q.x) * (p.x - q.x) + (p.z - q.z) * (p.z - q.z);
                    if (sq < bestSq) { bestSq = sq; best = s; }
                }
                return best;
            }

            public float NearestAnywhere(Vector3 q) => Nearest(q, Length * 0.5f, Length * 0.5f);
        }

        WorldLayout layout;
        VehicleController car;
        VehicleCamera cam;
        VehicleInput input;
        SkidmarkRenderer skid;
        FallRecovery recovery;
        CollisionCounter collisions;
        StreamWriter file;
        readonly List<string> rows = new List<string>();
        readonly WaitForFixedUpdate step = new WaitForFixedUpdate();
        readonly RaycastHit[] hits = new RaycastHit[16];
        bool previousRunInBackground;
        int errors;

        public void Begin(VehicleController vehicle, VehicleCamera camera, FallRecovery fallRecovery)
        {
            car = vehicle;
            cam = camera;
            recovery = fallRecovery;
            input = car.GetComponent<VehicleInput>();
            skid = car.GetComponent<SkidmarkRenderer>();
            collisions = car.gameObject.AddComponent<CollisionCounter>();
            layout = WorldLayout.Parse(File.ReadAllText(WorldLayout.JsonPath));
            previousRunInBackground = Application.runInBackground;
            Application.runInBackground = true;
            Application.logMessageReceived += CountErrors;

            string path = Path.GetFullPath(Path.Combine(Application.dataPath, "../../SourceAssets/Exports/world_tests.txt"));
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            file = new StreamWriter(path) { AutoFlush = true };
            StartCoroutine(RunAll());
        }

        void OnDestroy()
        {
            Application.logMessageReceived -= CountErrors;
            Application.runInBackground = previousRunInBackground;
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

        IEnumerator RunAll()
        {
            Time.timeScale = FastTimeScale;
            Log("Road data repairs: " + (layout.Repairs.Length > 0 ? layout.Repairs : "none"));
            yield return step;
            yield return Guard("Road raycasts", Raycasts(), 120f);
            yield return Guard("Wheels on asphalt", WheelsOnRoads(), 600f);
            yield return Guard("Wheels on grass", WheelsOnGrass(), 120f);
            yield return Guard("Tyre marks on road", TyreMarks(), 30f);
            yield return Guard("Junctions at 50 km/h", Junctions(), 900f);
            yield return Guard("Autopilot Crown Loop", Autopilot("Crown Loop"), 900f);
            yield return Guard("Autopilot Valley Road", Autopilot("Valley Road"), 300f);
            yield return Guard("Autopilot City North Street", Autopilot("City North Street"), 300f);
            yield return Guard("Autopilot Industrial Road", Autopilot("Industrial Road"), 300f);
            yield return Guard("Fall recovery", FallTest(), 60f);
            yield return Guard("Frame rate", FrameRate(), 600f);
            Result("Audio listeners", "1", FindObjectsByType<AudioListener>().Length.ToString(), FindObjectsByType<AudioListener>().Length == 1);

            Log("== SUMMARY (test | target | measured | result) ==");
            foreach (string row in rows) Log(row);
            Log("Console errors during run: " + errors);
            Log("RUN COMPLETE");
            EditorApplication.isPlaying = false;
        }

        /// <summary>Runs one test with a real-time limit; a timeout or exception is reported as NOT TESTED.</summary>
        IEnumerator Guard(string name, IEnumerator test, float limit)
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
                if (Time.realtimeSinceStartup - start > limit)
                {
                    rows.Add(name + " | - | NOT TESTED (time limit) | -");
                    Log("  NOT TESTED: time limit");
                    break;
                }
                yield return stack.Peek().Current;
            }
            input.ClearOverride();
            Time.timeScale = FastTimeScale;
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

        IEnumerator Wait(float seconds)
        {
            for (float end = Time.time + seconds; Time.time < end;) yield return step;
        }

        void Put(Vector3 position, Vector3 direction)
        {
            Drive(0f);
            car.Teleport(position + Vector3.up * 0.03f, Quaternion.LookRotation(direction, Vector3.up));
        }

        /// <summary>First collider below the point that is not the car.</summary>
        bool Ground(Vector3 from, float length, out RaycastHit hit)
        {
            hit = default;
            float best = float.MaxValue;
            int count = Physics.RaycastNonAlloc(from, Vector3.down, hits, length, ~0, QueryTriggerInteraction.Ignore);
            for (int i = 0; i < count; i++)
            {
                if (hits[i].collider.attachedRigidbody == car.Body || hits[i].distance >= best) continue;
                best = hits[i].distance;
                hit = hits[i];
            }
            return best < float.MaxValue;
        }

        float Grass() => 0.25f * (car.WheelGrass(0) + car.WheelGrass(1) + car.WheelGrass(2) + car.WheelGrass(3));
        bool AllGrounded() => car.WheelGrounded(0) && car.WheelGrounded(1) && car.WheelGrounded(2) && car.WheelGrounded(3);

        // ---------------------------------------------------------------- raycasts

        /// <summary>Data height of the top road surface: a bigger road wins where its asphalt covers the point.</summary>
        float ExpectedHeight(int road, Vector3 q, float own)
        {
            for (int other = 0; other < road; other++)
            {
                if (!layout.InJunction(q)) break;
                Vector3 c = layout.roads[other].Closest(q, out _, out float distance);
                if (distance <= layout.roads[other].HalfWidth) return c.y;
            }
            return own;
        }

        IEnumerator Raycasts()
        {
            int samples = 0, misses = 0;
            float worst = 0f, worstBlend = 0f, worstStep = 0f;
            string worstAt = "", blendAt = "", stepAt = "", missAt = "";
            for (int r = 0; r < layout.roads.Length; r++)
            {
                WorldLayout.Road road = layout.roads[r];
                var data = new Line(layout, r);
                float edge = road.HalfWidth - 0.2f;
                foreach (float offset in new[] { 0f, -edge, edge })
                {
                    float a = float.NaN, b = float.NaN;   // the two previous heights on this line
                    for (float d = 0f; d < data.Length; d += 2f)
                    {
                        int segment = 0;
                        Vector3 centre = data.At(d);
                        Vector3 own = road.Closest(centre, out segment, out _);
                        Vector3 f = data.Direction(d);
                        Vector3 q = centre + new Vector3(f.z, 0f, -f.x).normalized * offset;
                        samples++;
                        if (!Ground(new Vector3(q.x, own.y + 3f, q.z), 8f, out RaycastHit hit)
                            || !hit.collider.TryGetComponent(out DrivingSurface surface) || surface.type != SurfaceType.Asphalt)
                        {
                            misses++;
                            missAt = $"{road.name} {q.ToString("F1")}";
                            a = b = float.NaN;
                            continue;
                        }
                        float y = hit.point.y;
                        float error = Mathf.Abs(y - ExpectedHeight(r, q, own.y));
                        bool blend = layout.InBlendZone(r, q);
                        if (blend && error > worstBlend) { worstBlend = error; blendAt = $"{road.name} {q.ToString("F0")}"; }
                        if (!blend && error > worst) { worst = error; worstAt = $"{road.name} {q.ToString("F0")}"; }
                        if (!float.IsNaN(a))
                        {
                            float bump = Mathf.Abs(y - 2f * b + a);   // change of grade, so hills are not "steps"
                            if (bump > worstStep) { worstStep = bump; stepAt = $"{road.name} {q.ToString("F0")}"; }
                        }
                        a = b; b = y;
                    }
                }
                yield return null;
            }
            Result("Raycasts hit road (centre + edges, every 2 m)", "all", $"{samples - misses}/{samples} {missAt}", misses == 0);
            Result("Height vs data, outside junction blends", "<= 3 cm", $"{F(worst * 100f)} cm {worstAt}", worst <= 0.03f);
            Result("Height vs data, side road inside junction blend", "<= 3 cm", $"{F(worstBlend * 100f)} cm {blendAt}", worstBlend <= 0.03f);
            Result("Step between neighbours", "<= 3 cm", $"{F(worstStep * 100f)} cm {stepAt}", worstStep <= 0.03f);
        }

        // ---------------------------------------------------------------- wheels

        IEnumerator WheelsOnRoads()
        {
            int places = 0, bad = 0;
            string last = "";
            for (int r = 0; r < layout.roads.Length; r++)
            {
                var line = new Line(layout, r);
                for (float d = 8f; d < line.Length - 8f; d += 100f)
                {
                    Put(line.At(d), line.Direction(d));
                    yield return Wait(0.4f);
                    places++;
                    if (AllGrounded() && Grass() <= 0f) continue;
                    bad++;
                    last = $"{layout.roads[r].name} at {line.At(d).ToString("F0")} grass {F(Grass(), 2)} grounded {AllGrounded()}";
                    Log("  " + last);
                }
            }
            Result("Wheels report asphalt (every 100 m, all roads)", "all", $"{places - bad}/{places}", bad == 0);
        }

        IEnumerator WheelsOnGrass()
        {
            int places = 0, good = 0;
            var random = new System.Random(7);
            for (int tries = 0; tries < 4000 && places < 12; tries++)
            {
                var q = new Vector3((float)random.NextDouble() * layout.size, 0f, (float)random.NextDouble() * layout.size);
                if (!Ground(q + Vector3.up * 310f, 340f, out RaycastHit hit)) continue;
                if (hit.point.y < 3f || hit.normal.y < 0.985f || !hit.collider.TryGetComponent(out TerrainCollider _)) continue;
                bool nearRoad = false;   // all four wheels must be clear of asphalt and shoulders
                foreach (WorldLayout.Road road in layout.roads)
                {
                    road.Closest(hit.point, out _, out float distance);
                    nearRoad |= distance < road.HalfWidth + 6f;
                }
                if (nearRoad) continue;
                places++;
                Put(hit.point + Vector3.up * 0.1f, Vector3.ProjectOnPlane(Vector3.forward, hit.normal));
                yield return Wait(1f);
                if (Grass() > 0.99f) good++;
                else Log($"  not grass at {hit.point.ToString("F0")}: {F(Grass(), 2)}");
            }
            Result("Terrain reports grass", "all spots", $"{good}/{places}", places > 0 && good == places);
        }

        IEnumerator TyreMarks()
        {
            int road = Find("Crown Loop");
            var line = new Line(layout, road);
            float d = line.NearestAnywhere(new Vector3(layout.spawn.x, 0f, layout.spawn.z));
            Put(line.At(d), line.Direction(d));
            yield return Wait(1f);
            int before = skid.SectionsWritten;
            for (float end = Time.time + 3f; Time.time < end;) { Drive(1f, 0f, 1f, true); yield return step; }
            Result("Tyre marks on the road (donut)", "> 0 sections", (skid.SectionsWritten - before).ToString(), skid.SectionsWritten > before);
        }

        int Find(string name)
        {
            for (int i = 0; i < layout.roads.Length; i++)
                if (layout.roads[i].name == name) return i;
            throw new Exception("no road " + name);
        }

        // ---------------------------------------------------------------- steering

        /// <summary>Pure pursuit: steers toward a point ahead on the line. travel is +1 or -1 along it.</summary>
        float SteerToward(Line line, float d, float travel)
        {
            float lookahead = Mathf.Clamp(5f + 0.35f * car.Speed, 8f, 32f);
            Vector3 local = car.transform.InverseTransformPoint(line.At(d + travel * lookahead));
            float alpha = Mathf.Atan2(local.x, local.z);
            float wheelAngle = Mathf.Atan(2f * WheelBase * Mathf.Sin(alpha) / lookahead) * Mathf.Rad2Deg;
            VehicleConfig c = car.Config;
            float t = Mathf.Clamp01(car.Speed / (c.steerFullSpeedKmh / 3.6f));
            float max = Mathf.Lerp(c.maxSteerAngle, c.minSteerAngle, Mathf.SmoothStep(0f, 1f, t));
            return Mathf.Clamp(wheelAngle / max, -1f, 1f);
        }

        void Follow(Line line, float d, float travel, float targetSpeed)
        {
            float over = car.ForwardSpeed - targetSpeed;
            float throttle = Mathf.Clamp01(-over * 0.35f + 0.12f);
            float brake = over > 1f && car.ForwardSpeed > 4f ? Mathf.Clamp01((over - 1f) * 0.25f) : 0f;
            Drive(brake > 0f ? 0f : throttle, brake, SteerToward(line, d, travel));
        }

        // ---------------------------------------------------------------- junctions

        IEnumerator Junctions()
        {
            var done = new List<Vector3>();
            int junctions = 0, drives = 0, failures = 0;
            float worstKick = 0f;
            const float speed = 50f / 3.6f;
            foreach (WorldLayout.Junction j in layout.junctions)
            {
                var centre = new Vector3(j.x, j.y, j.z);
                if (done.Exists(p => WorldLayout.Flat(p, centre) < 2f)) continue;
                done.Add(centre);
                junctions++;
                var roads = new List<int>();
                foreach (WorldLayout.Junction other in layout.junctions)
                    if (WorldLayout.Flat(new Vector3(other.x, 0f, other.z), centre) < 2f)
                        foreach (int r in other.roads)
                            if (!roads.Contains(r)) roads.Add(r);

                foreach (int road in roads)
                {
                    var line = new Line(layout, road);
                    float at = line.NearestAnywhere(centre);
                    foreach (float travel in new[] { 1f, -1f })
                    {
                        float behind = line.Closed ? 100f : travel > 0f ? at : line.Length - at;
                        float ahead = line.Closed ? 100f : travel > 0f ? line.Length - at : at;
                        if (behind < 30f) continue;   // this road does not arrive from that side
                        float from = Mathf.Min(behind - 3f, 55f);
                        // A road that ends here is driven on to the middle of the other road.
                        float to = ahead >= 30f ? 30f : 3f;

                        float d = at - travel * from;
                        Put(line.At(d), line.Direction(d) * travel);
                        car.Body.linearVelocity = line.Direction(d) * (travel * speed);
                        drives++;
                        int hitsBefore = collisions.Count, airborne = 0;
                        float kick = 0f, lastVy = float.NaN, lowest = speed, t0 = Time.time;
                        while (travel * (at + travel * to - d) > 0f && Time.time - t0 < 12f)
                        {
                            d = line.Nearest(car.Body.position, d, 4f);
                            Follow(line, d, travel, speed);
                            yield return step;
                            if (travel * (d - at) < -25f) continue;   // still settling from the launch
                            if (!AllGrounded()) airborne++;
                            float vy = car.Body.linearVelocity.y;
                            if (!float.IsNaN(lastVy)) kick = Mathf.Max(kick, Mathf.Abs(vy - lastVy));
                            lastVy = vy;
                            lowest = Mathf.Min(lowest, car.Speed);
                        }
                        worstKick = Mathf.Max(worstKick, kick);
                        bool timedOut = Time.time - t0 >= 12f;
                        bool ok = airborne == 0 && collisions.Count == hitsBefore && kick < 0.25f && lowest > speed * 0.8f && !timedOut;
                        if (!ok) failures++;
                        Log($"  {layout.roads[road].name} through ({F(j.x, 0)}, {F(j.z, 0)}) dir {travel:+0;-0}: airborne steps {airborne}, hits {collisions.Count - hitsBefore}, " +
                            $"max vy change {F(kick, 3)} m/s, min {F(lowest * 3.6f)} km/h{(ok ? "" : "  <-- FAIL")}");
                    }
                }
            }
            Result($"Junction drive-through ({junctions} junctions)", "no jump, no hit", $"{drives - failures}/{drives} drives clean, worst vy change {F(worstKick, 3)} m/s/step", failures == 0);
        }

        // ---------------------------------------------------------------- autopilot

        IEnumerator Autopilot(string name)
        {
            int road = Find(name);
            var line = new Line(layout, road);
            float halfWidth = layout.roads[road].HalfWidth;

            // Speed for each 4 m: cornering at 7 m/s2, then braking zones at 7 m/s2 before the slow parts.
            const float ds = 4f, lateral = 7f, decel = 7f, top = 62f;
            int n = Mathf.CeilToInt(line.Length / ds) + 1;
            var limit = new float[n];
            for (int i = 0; i < n; i++)
            {
                Vector3 a = line.Direction(i * ds - 6f), b = line.Direction(i * ds + 6f);
                float turn = Vector2.Angle(new Vector2(a.x, a.z), new Vector2(b.x, b.z)) * Mathf.Deg2Rad;
                limit[i] = turn < 0.002f ? top : Mathf.Min(top, Mathf.Sqrt(lateral * 12f / turn));
                if (!line.Closed && i * ds > line.Length - 25f) limit[i] = Mathf.Min(limit[i], 5f);
            }
            for (int pass = 0; pass < 2; pass++)
                for (int i = n - 1; i >= 0; i--)
                {
                    int next = i + 1 < n ? i + 1 : line.Closed ? 0 : i;
                    limit[i] = Mathf.Min(limit[i], Mathf.Sqrt(limit[next] * limit[next] + 2f * decel * ds));
                }

            float start = line.Closed ? line.NearestAnywhere(new Vector3(layout.spawn.x, 0f, layout.spawn.z)) : 6f;
            float goal = line.Closed ? line.Length : line.Length - 16f - start;
            float d = start, travelled = 0f, maxOffset = 0f, topSpeed = 0f, highway = 0f, offSteps = 0f, t0 = Time.time;
            float lastProgress = 0f, lastProgressAt = Time.time, nextPrint = 0f;
            int hitsBefore = collisions.Count;
            string offAt = "", stuck = "";
            Put(line.At(d), line.Direction(d));
            yield return Wait(1f);
            t0 = Time.time;
            lastProgressAt = t0;

            while (travelled < goal)
            {
                int i = Mathf.Clamp(Mathf.RoundToInt(Mathf.Repeat(d + car.Speed * 0.25f, line.Length) / ds), 0, n - 1);
                Follow(line, d, 1f, limit[i]);
                yield return step;

                float now = line.Nearest(car.Body.position, d, 6f);
                float moved = now - d;
                travelled += moved;
                d = now;
                float offset = WorldLayout.Flat(line.At(d), car.Body.position);
                maxOffset = Mathf.Max(maxOffset, offset);
                topSpeed = Mathf.Max(topSpeed, car.SpeedKmh);
                if (layout.InZone("Coastal Highway", car.Body.position)) highway = Mathf.Max(highway, car.SpeedKmh);
                if (offset > halfWidth - 1f || Grass() > 0f)
                {
                    offSteps++;
                    offAt = $"{car.Body.position.ToString("F0")} offset {F(offset)} m at {F(car.SpeedKmh)} km/h";
                }
                if (travelled > lastProgress + 5f) { lastProgress = travelled; lastProgressAt = Time.time; }
                if (Time.time - lastProgressAt > 6f || offset > halfWidth + 8f)
                {
                    stuck = $"stuck/off at {car.Body.position.ToString("F0")}, {F(travelled, 0)} m";
                    break;
                }
                if (travelled >= nextPrint) { Log($"  {F(travelled, 0)} m {F(car.SpeedKmh)} km/h offset {F(offset)} m y {F(car.Body.position.y)}"); nextPrint += 500f; }
            }

            float time = Time.time - t0;
            int bumps = collisions.Count - hitsBefore;
            bool complete = stuck.Length == 0;
            Result($"Autopilot {name}: completes", "yes", complete ? $"yes, {F(travelled, 0)} m in {F(time)} s" : stuck, complete);
            Result($"Autopilot {name}: stays on road", "no wheel off, no hits", $"max offset {F(maxOffset, 2)} of {F(halfWidth)} m, off-road {F(offSteps * Time.fixedDeltaTime, 2)} s {offAt}, hits {bumps} {(bumps > 0 ? collisions.Last : "")}", offSteps == 0f && bumps == 0);
            if (line.Closed)
                Result("Crown Loop lap time / top speed on highway", "recorded", $"{F(time)} s, {F(highway)} km/h (overall {F(topSpeed)})", complete);
        }

        // ---------------------------------------------------------------- fall recovery

        IEnumerator FallTest()
        {
            var spots = new[] { new Vector3(2420f, 1f, 600f), new Vector3(2200f, 1f, 1330f), new Vector3(1600f, 1f, 30f) };
            int good = 0;
            foreach (Vector3 spot in spots)
            {
                int before = recovery.Recoveries;
                Put(spot, Vector3.forward);
                yield return Wait(5f);
                Vector3 p = car.Body.position;
                float best = float.MaxValue;
                int road = 0;
                for (int r = 0; r < layout.roads.Length; r++)
                {
                    layout.roads[r].Closest(p, out _, out float distance);
                    if (distance < best) { best = distance; road = r; }
                }
                var line = new Line(layout, road);
                float align = Mathf.Abs(Vector3.Dot(car.transform.forward, line.Direction(line.NearestAnywhere(p))));
                bool ok = recovery.Recoveries == before + 1 && best < 2.5f && car.Speed < 0.5f && align > 0.98f && AllGrounded() && car.transform.up.y > 0.95f;
                if (ok) good++;
                Log($"  from {spot.ToString("F0")}: recoveries {recovery.Recoveries - before}, on {layout.roads[road].name} {F(best, 2)} m from centre, speed {F(car.Speed, 2)}, alignment {F(align, 3)}");
            }
            Result("Fall recovery", "back on road, aligned, stopped", $"{good}/{spots.Length}", good == spots.Length);
        }

        // ---------------------------------------------------------------- frame rate

        IEnumerator FrameRate()
        {
            Time.timeScale = 1f;
            Camera view = cam.GetComponent<Camera>();
            var target = new RenderTexture(1920, 1080, 24);
            var pixel = new Texture2D(1, 1, TextureFormat.RGB24, false);
            int vSync = QualitySettings.vSyncCount, fps = Application.targetFrameRate;
            QualitySettings.vSyncCount = 0;
            Application.targetFrameRate = -1;
            view.targetTexture = target;
            try
            {
                int loop = Find("Crown Loop");
                var line = new Line(layout, loop);
                Vector3 summit = line.P[0];
                foreach (Vector3 p in line.P) if (p.y > summit.y) summit = p;

                var spots = new (string name, int road, Vector3 near)[]
                {
                    ("city", Find("City Street 430"), new Vector3(1150f, 8f, 430f)),
                    ("highway", loop, new Vector3(2150f, 14f, 850f)),
                    ("bridge", loop, new Vector3(2150f, 13f, 1260f)),
                    ("mountain top", loop, summit),
                };
                foreach (var spot in spots)
                {
                    var at = new Line(layout, spot.road);
                    float d = at.NearestAnywhere(spot.near);
                    Put(at.At(d), at.Direction(d));
                    for (int i = 0; i < 90; i++) yield return null;

                    int frames = 0;
                    float t0 = Time.realtimeSinceStartup;
                    bool focused = true;
                    while (Time.realtimeSinceStartup - t0 < 4f) { yield return null; frames++; focused &= Application.isFocused; }
                    float measured = frames / (Time.realtimeSinceStartup - t0);

                    // Cost of one 1080p render on its own, waiting for the GPU. Independent of editor throttling.
                    var watch = new System.Diagnostics.Stopwatch();
                    const int renders = 60;
                    for (int i = -5; i < renders; i++)
                    {
                        if (i == 0) watch.Start();
                        RenderPipeline.SubmitRenderRequest(view, new UniversalRenderPipeline.SingleCameraRequest { destination = target });
                        RenderTexture.active = target;
                        pixel.ReadPixels(new Rect(0f, 0f, 1f, 1f), 0, 0);
                        RenderTexture.active = null;
                    }
                    float ms = (float)watch.Elapsed.TotalMilliseconds / renders;

                    if (focused) Result($"Frame rate, {spot.name}, 1920x1080", ">= 60 fps (Editor)", $"{F(measured)} fps; render alone {F(ms, 2)} ms", measured >= 60f);
                    else rows.Add($"Frame rate, {spot.name}, 1920x1080 | >= 60 fps | NOT TESTED (Editor not focused); render alone {F(ms, 2)} ms | -");
                    Log($"  {spot.name}: {F(measured)} fps, focused {focused}, render {F(ms, 2)} ms");
                }
            }
            finally
            {
                view.targetTexture = null;
                target.Release();
                Destroy(target);
                Destroy(pixel);
                QualitySettings.vSyncCount = vSync;
                Application.targetFrameRate = fps;
            }
        }
    }
}
#endif

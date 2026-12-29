using System;
using System.Collections.Generic;
using Redline.Events;
using Redline.Racing;
using Redline.Vehicle;
using UnityEngine;

namespace Redline.Police
{
    public enum ChaseState { None, Chasing, Ended }

    /// <summary>
    /// The pooled police cars: two patrols in free roam, the chase with its heat, roadblock, escape and arrest,
    /// and the two cars that join a race with police on. The HUD, minimap and menu only read.
    /// </summary>
    public class PoliceManager : MonoBehaviour
    {
        public const string RecordId = "chase_best";
        public const float EscapeDistance = 200f, EscapeSeconds = 10f;
        public const float BustKmh = 10f, BustRange = 8f, BustSeconds = 4f;
        public const float RaceJoinSeconds = 25f;
        public const float MinGap = 5f;
        public const float PressSeconds = 6f, AsideSeconds = 14f;      // apart again within 10 s
        const float PressRange = 12f;       // a margin over the 10 m that counts as being on top of a car
        const float CarLength = 4.9f;
        const int Chasers = 4, Pool = 6, Patrols = 2;       // the last two are for the roadblock
        const float BustGrace = 4f;                         // from the menu the chase starts beside a parked car
        static readonly int[] CarsAtHeat = { 1, 2, 4 };
        static readonly float[] HeatAt = { 0f, 30f, 70f };
        static readonly float[] TopSpeed = { 55f, 63f, 72f };

        [SerializeField] EventManager events;
        [SerializeField] RaceManager races;
        [SerializeField] DriftEventManager drift;
        [SerializeField] Camera view;
        [SerializeField] PoliceCar prefab;

        readonly PoliceCar[] pool = new PoliceCar[Pool];
        readonly float[] movedAt = new float[Pool];
        readonly Racer[] marks = new Racer[Patrols];        // police as seen by the rivals
        readonly Racer[] quarry = new Racer[Patrols];
        // Race: whom each car is pressing and for how long, and whom it has just let go.
        readonly Racer[] pressed = new Racer[Patrols], shunned = new Racer[Patrols];
        readonly float[] pressFor = new float[Patrols], asideFor = new float[Patrols];
        readonly Plane[] frustum = new Plane[6];
        RoadGraph graph;
        VehicleController car;
        VehicleInput input;
        float think, heatClock, reinforceIn, roadblockIn, roadblockAge, escape, bust, endedFor, quarryIn, hitAgain;
        bool resultShown, raceOn;

        public ChaseState State { get; private set; }
        public int Heat { get; private set; }
        public float ChaseTime { get; private set; }
        public float EscapeProgress => escape / EscapeSeconds;
        public float BustProgress => bust / BustSeconds;
        public bool Escaped { get; private set; }
        public int Points { get; private set; }
        public bool NewRecord { get; private set; }
        public int PoliceHits { get; private set; }
        public bool RoadblockUp => pool[Chasers] != null && pool[Chasers].gameObject.activeSelf
                                   || pool[Chasers + 1] != null && pool[Chasers + 1].gameObject.activeSelf;
        /// <summary>The widest clear way past the roadblock, metres of asphalt.</summary>
        public float RoadblockGap { get; private set; }
        public Vector3 RoadblockAt { get; private set; }
        public Vector3 RoadblockForward { get; private set; }
        public float RoadblockWidth { get; private set; }
        public IReadOnlyList<PoliceCar> Cars => pool;      // fixed length; filled on Awake
        public RoadGraph Graph => graph;
        public bool RaceCarsOut => raceOn;
        public int Out
        {
            get
            {
                int n = 0;
                foreach (PoliceCar p in pool) if (p != null && p.gameObject.activeSelf) n++;
                return n;
            }
        }
        /// <summary>Set by tests that drive about without wanting company.</summary>
        public bool PatrolsOff { get; set; }

        public event Action ResultReady;

        void Awake() => EnsureInitialised();

        void EnsureInitialised()
        {
            if (graph != null) return;
            car = events.Car;
            input = events.Input;
            graph = new RoadGraph(events.Map);
            for (int i = 0; i < Pool; i++)
            {
                pool[i] = Instantiate(prefab, transform);
                pool[i].name = "Police " + (i + 1);
                pool[i].driver.Init(this, graph);
                pool[i].Hit += OnHit;
                pool[i].gameObject.SetActive(false);
            }
            for (int i = 0; i < Patrols; i++)
                marks[i] = new Racer { name = "Police", car = pool[i].car, rival = null };
        }

        /// <summary>Police belong to free roam: not during a sprint, a drift event or a race without them.</summary>
        bool FreeRoam => !races.Active && !drift.Active && events.ActiveSprint == null;

        // ---------------------------------------------------------------- chase control

        /// <summary>Starts a chase at once, with one car on the road behind the player.</summary>
        public void StartChase()
        {
            EnsureInitialised();
            Clear();
            events.Abandon();
            int node = graph.Walk(graph.Nearest(car.Body.position), -car.transform.forward, 45f, out Vector3 away);
            Vector3 toward = car.Body.position - graph.pos[node];
            toward.y = 0f;
            Place(0, graph.pos[node], toward.sqrMagnitude > 1f ? toward : -away);
            Begin(0);
        }

        public void QuitChase()
        {
            if (State == ChaseState.None) return;
            Clear();
            events.Suspended = false;
        }

        /// <summary>Puts every police car away.</summary>
        public void Clear()
        {
            if (graph == null) return;
            foreach (PoliceCar p in pool) p.gameObject.SetActive(false);
            if (raceOn) races.RemoveObstacles();
            raceOn = false;
            State = ChaseState.None;
            Heat = 0;
            ChaseTime = heatClock = escape = bust = endedFor = 0f;
            resultShown = Escaped = NewRecord = false;
            Points = PoliceHits = 0;
            RoadblockGap = 0f;
        }

        void Begin(int first)
        {
            State = ChaseState.Chasing;
            events.Abandon();           // a drift zone half driven does not count
            events.Suspended = true;
            Heat = 1;
            ChaseTime = heatClock = escape = bust = 0f;
            reinforceIn = 1f;
            roadblockIn = 8f;
            PoliceHits = 0;
            resultShown = Escaped = NewRecord = false;
            for (int i = 0; i < Chasers; i++)
                if (pool[i].gameObject.activeSelf) Chase(i);
            events.Sound(Cue.Go);
        }

        void Chase(int i)
        {
            PoliceCar p = pool[i];
            p.driver.SetMode(PoliceMode.Chase, car);
            p.driver.Role = i;
            p.driver.TopSpeed = TopSpeed[Mathf.Max(0, Heat - 1)];
            p.Lights = true;
        }

        void End(bool escaped)
        {
            State = ChaseState.Ended;
            Escaped = escaped;
            endedFor = 0f;
            Points = Mathf.RoundToInt(ChaseTime * 10f) + 200 * (Heat - 1) + (escaped ? 500 : 0);
            NewRecord = events.Records.Submit(RecordId, Points, Heat, false);
            foreach (PoliceCar p in pool)
                if (p.gameObject.activeSelf) p.driver.SetMode(PoliceMode.Parked);
            events.Sound(NewRecord ? Cue.Record : Cue.Star);
        }

        void OnHit(PoliceCar p, Collision collision)
        {
            if (collision.rigidbody != car.Body) return;
            if (State == ChaseState.None && !raceOn && FreeRoam)
            {
                Begin(Array.IndexOf(pool, p));
                return;
            }
            if (State == ChaseState.Chasing && hitAgain <= 0f)
            {
                hitAgain = 2f;
                PoliceHits++;
                heatClock += 8f;       // hitting them brings the next level closer
            }
        }

        // ---------------------------------------------------------------- simulation

        void FixedUpdate()
        {
            EnsureInitialised();
            float dt = Time.fixedDeltaTime;
            hitAgain -= dt;
            think -= dt;
            bool slow = think <= 0f;        // placing and listening: four times a second
            if (slow) think = 0.25f;

            if (races.Active && races.PoliceRace) RaceTick(dt, slow);
            else
            {
                if (raceOn) Clear();
                if (!FreeRoam) { if (Out > 0 || State != ChaseState.None) Clear(); }
                else if (State == ChaseState.None) Patrol(slow);
                else if (State == ChaseState.Chasing) ChaseTick(dt, slow);
                else Ended(dt);
            }
            if (slow) Sirens();
        }

        void Patrol(bool slow)
        {
            if (PatrolsOff)
            {
                for (int i = 0; i < Patrols; i++) pool[i].gameObject.SetActive(false);
                return;
            }
            Vector3 player = car.Body.position;
            for (int i = 0; i < Patrols; i++)
            {
                PoliceCar p = pool[i];
                if (!p.gameObject.activeSelf)
                {
                    if (slow && Spawn(i, player, 220f, 600f)) p.driver.SetMode(PoliceMode.Patrol);
                    continue;
                }
                float d = Vector3.Distance(p.car.Body.position, player);
                if (d < 60f && car.SpeedKmh > 160f && LineOfSight(p.car.Body.position, car)) { Begin(i); return; }
                if (slow && Lost(p, d, 700f) && Spawn(i, player, 220f, 500f)) p.driver.SetMode(PoliceMode.Patrol);
            }
        }

        bool Lost(PoliceCar p, float distance, float far) =>
            p.car.Body.position.y < -2f
            || (distance > far || p.driver.Stuck > 8f || Vector3.Dot(p.car.transform.up, Vector3.up) < 0.3f) && !InView(p.car.Body.position);

        void ChaseTick(float dt, bool slow)
        {
            ChaseTime += dt;
            heatClock += dt;
            int heat = heatClock >= HeatAt[2] ? 3 : heatClock >= HeatAt[1] ? 2 : 1;
            if (heat != Heat)
            {
                Heat = heat;
                for (int i = 0; i < Chasers; i++)
                    if (pool[i].gameObject.activeSelf) pool[i].driver.TopSpeed = TopSpeed[heat - 1];
                events.Sound(Cue.Checkpoint);
            }

            Vector3 player = car.Body.position;
            float nearest = float.MaxValue;
            bool seen = false;
            int chasing = 0;
            for (int i = 0; i < Pool; i++)
            {
                PoliceCar p = pool[i];
                if (!p.gameObject.activeSelf) continue;
                if (i < Chasers) chasing++;
                float d = Vector3.Distance(p.car.Body.position, player);
                nearest = Mathf.Min(nearest, d);
                if (d <= EscapeDistance && !seen) seen = LineOfSight(p.car.Body.position, car);
                // Left far behind (or wedged): comes back on a road, out of view, never close.
                if (i < Chasers && slow && Time.time - movedAt[i] > 15f && Lost(p, d, 350f) && Spawn(i, player, 210f, 300f))
                    Chase(i);
            }

            if (slow && chasing < CarsAtHeat[Heat - 1] && (reinforceIn -= 0.25f) <= 0f)
                for (int i = 0; i < Chasers; i++)
                    if (!pool[i].gameObject.activeSelf)
                    {
                        if (Spawn(i, player, 210f, 320f)) { Chase(i); reinforceIn = 2f; }
                        break;
                    }

            Roadblock(dt, slow);

            // Out of reach and out of sight for long enough: away.
            if (nearest > EscapeDistance && !seen) escape += dt;
            else escape = 0f;
            bool caught = car.SpeedKmh < BustKmh && nearest < BustRange && ChaseTime > BustGrace;
            bust = caught ? bust + dt : Mathf.Max(0f, bust - 2f * dt);

            if (bust >= BustSeconds) End(false);
            else if (escape >= EscapeSeconds) End(true);
        }

        void Ended(float dt)
        {
            endedFor += dt;
            if (resultShown || endedFor < 1.5f) return;
            resultShown = true;
            ResultReady?.Invoke();
        }

        // ---------------------------------------------------------------- roadblock

        void Roadblock(float dt, bool slow)
        {
            Vector3 player = car.Body.position;
            if (RoadblockUp)
            {
                roadblockAge += dt;
                float past = Vector3.Dot(player - RoadblockAt, RoadblockForward);
                if (slow && (past > 90f || roadblockAge > 45f) && !InView(RoadblockAt))
                {
                    pool[Chasers].gameObject.SetActive(false);
                    pool[Chasers + 1].gameObject.SetActive(false);
                    roadblockIn = 20f;
                }
                return;
            }
            if (Heat < 3 || !slow || (roadblockIn -= 0.25f) > 0f || car.Speed < 8f) return;

            Vector3 way = car.Body.linearVelocity;
            int node = graph.Walk(graph.Nearest(player), way, Mathf.Clamp(car.Speed * 5f, 150f, 280f), out Vector3 heading);
            Vector3 at = graph.pos[node];
            if ((at - player).magnitude < 120f || InView(at) || Crowded(at, 14f, -1)) return;
            PlaceRoadblock(at, heading, graph.half[node] * 2f);
        }

        /// <summary>
        /// One car from the edge, and on a wide road a second from the other edge, always leaving at least
        /// MinGap of asphalt open.
        /// </summary>
        public void PlaceRoadblock(Vector3 at, Vector3 forward, float width)
        {
            EnsureInitialised();
            forward.y = 0f;
            forward.Normalize();
            var right = new Vector3(forward.z, 0f, -forward.x);
            float half = width * 0.5f, spare = width - (MinGap + 0.6f);
            if (spare < CarLength) return;
            int cars = spare >= 2f * CarLength ? 2 : 1;
            RoadblockAt = at;
            RoadblockForward = forward;
            RoadblockWidth = width;
            roadblockAge = 0f;
            float first = UnityEngine.Random.value < 0.5f ? -1f : 1f;
            for (int k = 0; k < cars; k++)
            {
                float side = k == 0 ? first : -first;
                int i = Chasers + k;
                Place(i, at + right * side * (half - CarLength * 0.5f), right * -side);
                pool[i].driver.SetMode(PoliceMode.Parked);
                pool[i].Lights = true;
            }
            RoadblockGap = width - cars * CarLength;
        }

        // ---------------------------------------------------------------- race

        void RaceTick(float dt, bool slow)
        {
            if (!raceOn)
            {
                if (Out > 0 || State != ChaseState.None) Clear();
                if (races.State != RaceState.Running || races.RaceTime < RaceJoinSeconds || !slow) return;
                raceOn = JoinRace();
                return;
            }
            if (races.RaceTime < RaceJoinSeconds - 1f) { Clear(); return; }     // restarted
            RaceRouteData route = races.Route;
            if ((quarryIn -= dt) <= 0f) { quarryIn = 3f; PickQuarry(); }
            for (int i = 0; i < Patrols; i++)
            {
                PoliceCar p = pool[i];
                Racer mark = marks[i];
                mark.s = p.driver.S;
                mark.lateral = p.driver.Lateral;
                Press(i, dt);
                Racer target = quarry[i];
                if (!slow || target == null) continue;
                float behind = route.Delta(p.driver.S, target.s);
                bool stuck = p.driver.Stuck > 5f || Mathf.Abs(p.driver.Lateral) > route.HalfWidthAt(p.driver.S) + 12f
                             || p.car.Body.position.y < -2f || Vector3.Dot(p.car.transform.up, Vector3.up) < 0.3f;
                if ((behind > 220f || behind < -250f || stuck) && Time.time - movedAt[i] > 6f)
                    PlaceOnRoute(i, target.s, 210f, 1f);        // ahead of its quarry, out of view
            }
        }

        bool JoinRace()
        {
            RaceRouteData route = races.Route;
            Racer last = null;
            foreach (Racer r in races.Standings)
                if (r.active && !r.finished) last = r;
            if (last == null) return false;
            for (int i = 0; i < Patrols; i++)
                if (!pool[i].gameObject.activeSelf && !PlaceOnRoute(i, last.s, 50f + 15f * i, -1f)) return false;
            quarryIn = 0f;
            for (int i = 0; i < Patrols; i++)
            {
                pressed[i] = shunned[i] = null;
                pressFor[i] = asideFor[i] = 0f;
                races.AddObstacle(marks[i]);
            }
            return true;
        }

        bool PlaceOnRoute(int i, float from, float distance, float direction)
        {
            RaceRouteData route = races.Route;
            for (int k = 0; k < 8; k++)
            {
                float s = route.Wrap(from + direction * (distance + 30f * k));
                Vector3 p = route.Point(s, route.LineAt(s));
                if (InView(p) || Crowded(p, 9f, i)) continue;
                Place(i, p, route.Direction(s));
                pool[i].driver.Race(route, s);
                pool[i].driver.TopSpeed = 75f;
                pool[i].Lights = true;
                marks[i].s = s;
                marks[i].active = true;
                return true;
            }
            return false;
        }

        /// <summary>
        /// One car is pressed for at most PressSeconds. Then the police car keeps out of the way for
        /// AsideSeconds and goes for somebody else.
        /// </summary>
        void Press(int i, float dt)
        {
            if (asideFor[i] > 0f) { asideFor[i] -= dt; return; }
            Vector3 position = pool[i].car.Body.position;
            Racer held = pressed[i];
            if (held == null || !held.active || held.finished || (held.car.Body.position - position).sqrMagnitude > PressRange * PressRange)
            {
                held = null;
                float near = PressRange * PressRange;
                foreach (Racer r in races.Racers)
                {
                    if (!r.active || r.finished) continue;
                    float d = (r.car.Body.position - position).sqrMagnitude;
                    if (d < near) { near = d; held = r; }
                }
                pressed[i] = held;
                pressFor[i] = 0f;
            }
            if (held == null || (pressFor[i] += dt) < PressSeconds) return;
            asideFor[i] = AsideSeconds;
            shunned[i] = held;
            quarry[i] = null;
            quarryIn = 0f;
        }

        /// <summary>The car a police car is keeping out of the way of, or null when it is free to press.</summary>
        public Racer LettingGo(PoliceDriver driver)
        {
            for (int i = 0; i < Patrols; i++)
                if (pool[i].driver == driver)
                    return asideFor[i] > 0f ? shunned[i] : null;
            return null;
        }

        /// <summary>Each car takes the fastest car near it, or the nearest one when none is near.</summary>
        void PickQuarry()
        {
            for (int i = 0; i < Patrols; i++)
            {
                Racer fastest = null, closest = null;
                float best = -1f, near = float.MaxValue;
                foreach (Racer r in races.Racers)
                {
                    if (!r.active || r.finished || r == shunned[i] || (i > 0 && r == quarry[0])) continue;
                    float d = Vector3.Distance(r.car.Body.position, pool[i].car.Body.position);
                    if (d < near) { near = d; closest = r; }
                    if (d < 120f && r.car.Speed > best) { best = r.car.Speed; fastest = r; }
                }
                // The one just let go only when there is nobody else.
                quarry[i] = fastest ?? closest ?? (shunned[i] != null && shunned[i].active && !shunned[i].finished ? shunned[i] : null);
            }
        }

        public Racer Quarry(PoliceDriver driver)
        {
            for (int i = 0; i < Patrols; i++)
                if (pool[i].driver == driver)
                    return quarry[i] != null && quarry[i].active && !quarry[i].finished ? quarry[i] : null;
            return null;
        }

        /// <summary>A race is over for the player and no car is left to go after.</summary>
        public bool RaceOver => races.State == RaceState.Finished;

#if UNITY_EDITOR
        /// <summary>Tests: a patrol exactly here, parked until it is told otherwise.</summary>
        public void PlacePatrol(int i, Vector3 at, Vector3 forward)
        {
            EnsureInitialised();
            Place(i, at, forward);
            pool[i].driver.SetMode(PoliceMode.Parked);
        }

        /// <summary>Tests: keeps a placed patrol parked.</summary>
        public void PlacePatrolHold(int i) => pool[i].driver.SetMode(PoliceMode.Parked);
#endif

#if DEBUG || UNITY_EDITOR
        /// <summary>Tests and the build check: moves the heat clock on.</summary>
        public void SkipToHeat(int heat) => heatClock = Mathf.Max(heatClock, HeatAt[heat - 1]);
#endif

        // ---------------------------------------------------------------- shared

        void Place(int i, Vector3 at, Vector3 forward)
        {
            PoliceCar p = pool[i];
            forward.y = 0f;
            Quaternion rotation = Quaternion.LookRotation(forward.sqrMagnitude > 1e-3f ? forward : Vector3.forward);
            p.gameObject.SetActive(true);
            p.car.Teleport(at + Vector3.up * 0.2f, rotation);
            movedAt[i] = Time.time;
        }

        /// <summary>On a road between min and max metres from a point, out of view and clear of other cars.</summary>
        bool Spawn(int i, Vector3 around, float min, float max)
        {
            int start = UnityEngine.Random.Range(0, graph.Count);
            int tries = 0;
            for (int k = 0; k < graph.Count && tries < 12; k++)
            {
                int node = (start + k * 7) % graph.Count;
                Vector3 p = graph.pos[node];
                float d = Vector3.Distance(p, around);
                if (d < min || d > max || graph.Degree(node) == 0) continue;
                tries++;
                if (InView(p) || Crowded(p, 9f, i)) continue;
                Vector3 along = graph.pos[graph.Link(node, 0)] - p;
                if (Vector3.Dot(along, around - p) < 0f) along = -along;
                Place(i, p, along);
                return true;
            }
            return false;
        }

        bool Crowded(Vector3 p, float range, int except)
        {
            if ((car.Body.position - p).sqrMagnitude < range * range) return true;
            for (int i = 0; i < Pool; i++)
                if (i != except && pool[i].gameObject.activeSelf && (pool[i].car.Body.position - p).sqrMagnitude < range * range)
                    return true;
            if (races.Active)
                foreach (Racer r in races.Racers)
                    if (r.active && (r.car.Body.position - p).sqrMagnitude < range * range) return true;
            return false;
        }

        /// <summary>On screen and not hidden behind the scenery.</summary>
        public bool InView(Vector3 position)
        {
            Vector3 p = position + Vector3.up * 0.8f, eye = view.transform.position;
            if ((p - eye).sqrMagnitude > 500f * 500f) return false;
            GeometryUtility.CalculateFrustumPlanes(view, frustum);
            if (!GeometryUtility.TestPlanesAABB(frustum, new Bounds(p, new Vector3(5f, 2.5f, 5f)))) return false;
            return !Physics.Linecast(eye, p + Vector3.up * 0.4f, out RaycastHit hit, ~(1 << 2), QueryTriggerInteraction.Ignore)
                   || hit.rigidbody == car.Body;
        }

        public bool LineOfSight(Vector3 from, VehicleController target)
        {
            return !Physics.Linecast(from + Vector3.up * 1.2f, target.Body.position + Vector3.up * 1f, out RaycastHit hit,
                       ~(1 << 2), QueryTriggerInteraction.Ignore) || hit.rigidbody == target.Body;
        }

        /// <summary>Keeps police cars off each other and, on patrol, off the player.</summary>
        public float Avoid(PoliceDriver driver, VehicleController self, float wanted, ref Vector3 aim)
        {
            for (int i = 0; i < Pool; i++)
            {
                PoliceCar p = pool[i];
                if (p.driver == driver || !p.gameObject.activeSelf) continue;
                wanted = Around(self, p.car, wanted, ref aim);
            }
            if (driver.Mode == PoliceMode.Patrol) wanted = Around(self, car, wanted, ref aim);
            return wanted;
        }

        static float Around(VehicleController self, VehicleController other, float wanted, ref Vector3 aim)
        {
            Vector3 local = self.transform.InverseTransformPoint(other.Body.position);
            if (local.z < -2f || local.z > 8f + self.Speed || Mathf.Abs(local.x) > 3f) return wanted;
            // Aim past its side, and do not run into the back of it.
            aim += self.transform.right * (local.x > 0f ? -3.5f : 3.5f);
            float safe = other.ForwardSpeed + Mathf.Max(0f, local.z - 7f) * 0.8f;
            return Mathf.Min(wanted, Mathf.Max(safe, 3f));
        }

        /// <summary>At most two sirens: the two police cars nearest the camera.</summary>
        void Sirens()
        {
            int a = -1, b = -1;
            float da = float.MaxValue, db = float.MaxValue;
            bool quiet = State == ChaseState.Ended;
            for (int i = 0; i < Pool && !quiet; i++)
            {
                if (!pool[i].gameObject.activeSelf || !pool[i].Lights) continue;
                float d = (pool[i].transform.position - view.transform.position).sqrMagnitude;
                if (d < da) { b = a; db = da; a = i; da = d; }
                else if (d < db) { b = i; db = d; }
            }
            for (int i = 0; i < Pool; i++)
                if (pool[i].gameObject.activeSelf) pool[i].Siren(i == a || i == b);
        }
    }
}

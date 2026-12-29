using System;
using System.Collections.Generic;
using Redline.Events;
using Redline.Vehicle;
using UnityEngine;
using UnityEngine.InputSystem;

namespace Redline.Racing
{
    public enum RaceMode { Race, Elimination }
    public enum RaceState { Idle, Countdown, Running, Finished }

    /// <summary>One car in a race, the player's included.</summary>
    public class Racer
    {
        public string name;
        public Color colour;
        public bool isPlayer, active, finished, eliminated, missed;
        public VehicleController car;
        public RivalDriver driver;       // null for the player
        public RivalCar rival;
        public float s, lateral, progress, finishTime, eliminatedAt;
        public int checkpoints, finishOrder;
        public readonly float[] passTime = new float[RaceManager.GapSlots];
        public int passed;               // gap slots filled
        public Vector3 previous;
    }

    /// <summary>Runs one race at a time: grid, countdown, positions, elimination and the result. The HUD only reads.</summary>
    public class RaceManager : MonoBehaviour
    {
        public const int GapSlots = 4000;
        const float GapStep = 10f;
        const float CountdownSeconds = 3f;
        public const float EliminationSeconds = 40f;
        const float MissedMargin = 40f;
        const float FallHeight = -2f;           // above the world's own FallRecovery
        const float CatchUp = 0.06f;
        const float QuitHold = 0.8f;
        const float MarkerRadius = 9f;
        public const int PlayerGridSlot = 5;

        [SerializeField] VehicleController car;
        [SerializeField] VehicleInput input;
        [SerializeField] EventManager events;
        [SerializeField] Camera view;
        [SerializeField] RaceRouteData[] routes;
        [Tooltip("Barriers and arrow signs of each route, shown only during its race.")]
        [SerializeField] GameObject[] routeObjects;
        [Tooltip("World start marker of each route.")]
        [SerializeField] Transform[] markers;
        [SerializeField] RivalCar rivalPrefab;

        readonly List<Racer> racers = new List<Racer>();
        readonly List<Racer> standings = new List<Racer>();
        readonly List<Racer> onRoad = new List<Racer>();      // the racers, and police cars when there are any
        readonly Plane[] frustum = new Plane[6];
        InputAction interact, restart;
        RivalDriver pilot;
        Racer player;
        float restartHeld, wrongWayTime, searchIn, slowTime;
        int finishCount;
        bool resultShown;

        public IReadOnlyList<RaceRouteData> Routes => routes;
        public IReadOnlyList<Transform> Markers => markers;
        public IReadOnlyList<Racer> Racers => racers;
        public IReadOnlyList<Racer> Standings => standings;
        public Racer Player => player;
        /// <summary>Everything a rival has to drive round.</summary>
        public IReadOnlyList<Racer> OnRoad => onRoad;
        /// <summary>Police asked for on the Races page. Only Race mode takes them.</summary>
        public bool PoliceOn { get; set; }
        /// <summary>This race has police.</summary>
        public bool PoliceRace { get; private set; }

        public void AddObstacle(Racer r) => onRoad.Add(r);
        public void RemoveObstacles() => onRoad.RemoveAll(r => !racers.Contains(r));
        public RaceState State { get; private set; }
        public RaceMode Mode { get; private set; }
        public Difficulty Difficulty { get; private set; }
        public int RouteIndex { get; private set; }
        public RaceRouteData Route => routes[RouteIndex];
        public float Countdown { get; private set; }
        public float RaceTime { get; private set; }
        public float EliminationIn { get; private set; }
        public bool WrongWay { get; private set; }
        /// <summary>Route whose start marker the car is in, or -1.</summary>
        public int Offered { get; private set; } = -1;
        public int PlayerPosition { get; private set; }
        public int Medal { get; private set; }
        public bool NewRecord { get; private set; }
        /// <summary>Goes up whenever a line of the result list changes.</summary>
        public int ResultsVersion { get; private set; }

        /// <summary>Tests: the computer drives the player's car too.</summary>
        public bool AutoDrive { get; set; }
        /// <summary>Tests: run without the player, who then has no grid place.</summary>
        public bool Spectate { get; set; }
        public bool CatchUpEnabled { get; set; } = true;
        /// <summary>Rivals kept for reuse, for the tests.</summary>
        public int PoolSize { get; private set; }

        /// <summary>The player's result is ready to be shown.</summary>
        public event Action ResultReady;
        /// <summary>A rival-only race or a marker asked for the Races page.</summary>
        public event Action<int> Requested;

        readonly RivalCar[] pool = new RivalCar[5];

        public bool Active => State != RaceState.Idle;
        public int Lap => player == null ? 1 : Mathf.Clamp((int)(Mathf.Max(0f, player.progress) / Route.lapLength) + 1, 1, Route.laps);
        public bool PlayerIsLast { get; private set; }

        public static string RecordId(RaceRouteData route, RaceMode mode, Difficulty difficulty, bool police = false) =>
            $"{route.id}_{mode}_{difficulty}{(police ? "_police" : "")}".ToLowerInvariant();

        void Awake()
        {
            EnsureInitialised();
            foreach (GameObject o in routeObjects) o.SetActive(false);
        }

        void EnsureInitialised()
        {
            if (interact != null) return;
            interact = new InputAction("RaceInteract", InputActionType.Button);
            interact.AddBinding("<Keyboard>/e");
            interact.AddBinding("<Gamepad>/buttonWest");
            restart = new InputAction("RaceRestart", InputActionType.Button);
            restart.AddBinding("<Keyboard>/backspace");
            restart.AddBinding("<Gamepad>/select");
        }

        void OnEnable()
        {
            EnsureInitialised();
            interact.Enable();
            restart.Enable();
        }

        void OnDisable()
        {
            interact.Disable();
            restart.Disable();
        }

        void OnDestroy()
        {
            interact?.Dispose();
            restart?.Dispose();
        }

        void Update()
        {
            if (input.Blocked) return;
            if (State == RaceState.Idle)
            {
                if (Offered >= 0 && interact.WasPressedThisFrame()) Requested?.Invoke(Offered);
                return;
            }
            if (State == RaceState.Finished) return;
            if (restart.IsPressed())
            {
                if (restartHeld >= 0f) restartHeld += Time.unscaledDeltaTime;
                if (restartHeld >= QuitHold) { Quit(); restartHeld = -1f; }
            }
            else
            {
                if (restartHeld > 0f) Restart();
                restartHeld = 0f;
            }
        }

        // ---------------------------------------------------------------- control

        public void Begin(int routeIndex, RaceMode mode, Difficulty difficulty)
        {
            Clear();
            RouteIndex = routeIndex;
            Mode = mode == RaceMode.Elimination && Route.allowsElimination ? mode : RaceMode.Race;
            Difficulty = difficulty;
            PoliceRace = PoliceOn && Mode == RaceMode.Race;

            events.Abandon();
            events.Suspended = true;
            Offered = -1;
            routeObjects[routeIndex].SetActive(true);

            int slot = 0;
            for (int i = 0; i < pool.Length; i++)
            {
                if (pool[i] == null)
                {
                    pool[i] = Instantiate(rivalPrefab, transform);
                    pool[i].name = "Rival " + DriverStyle.All[i].name;
                    PoolSize++;
                }
                RivalCar rival = pool[i];
                rival.gameObject.SetActive(true);
                DriverStyle style = DriverStyle.All[i];
                rival.ApplyColour(style.colour);
                Racer r = new Racer { name = style.name, colour = style.colour, car = rival.car, driver = rival.driver, rival = rival };
                racers.Add(r);
                Place(r, slot++);
                rival.car.PowerScale = 1f;
                rival.driver.Begin(this, r, Route, style, difficulty, 1000 * routeIndex + 100 * (int)difficulty + i);
            }

            if (!Spectate)
            {
                player = new Racer { name = "You", colour = new Color(0.25f, 1f, 0.45f), isPlayer = true, car = car };
                racers.Add(player);
                Place(player, PlayerGridSlot);
                if (AutoDrive) StartPilot();
            }
            standings.AddRange(racers);
            onRoad.AddRange(racers);
            Sort();

            State = RaceState.Countdown;
            Countdown = CountdownSeconds;
            RaceTime = 0f;
            EliminationIn = EliminationSeconds;
            events.Sound(Cue.Countdown);
        }

        void Place(Racer r, int slot)
        {
            float back = 6f + 5.5f * slot;
            float s = Route.Wrap(Route.startS - back);
            float side = slot % 2 == 0 ? -2.8f : 2.8f;
            r.car.Teleport(Route.Point(s, side) + Vector3.up * 0.1f, Quaternion.LookRotation(Route.Direction(s)));
            r.car.Body.constraints = RigidbodyConstraints.FreezePositionX | RigidbodyConstraints.FreezePositionZ;
            r.active = true;
            r.s = s;
            r.lateral = side;
            r.progress = -back;
            r.previous = r.car.Body.position;
            if (r.isPlayer) input.Locked = true;
        }

        void StartPilot()
        {
            if (pilot == null && !car.TryGetComponent(out pilot)) pilot = car.gameObject.AddComponent<RivalDriver>();
            pilot.Bind(car, input);
            pilot.enabled = true;
            pilot.Begin(this, player, Route, DriverStyle.All[1], Difficulty, 7);
        }

        void StopPilot()
        {
            if (pilot != null) pilot.enabled = false;
            input.ClearOverride();
        }

        /// <summary>Barriers and arrows of a route, also used by the drift events.</summary>
        public void ShowBarriers(int route, bool on) => routeObjects[route].SetActive(on);

        public void Restart()
        {
            if (Active) Begin(RouteIndex, Mode, Difficulty);
        }

        /// <summary>Ends the race, puts the rivals away and lets the other events run again.</summary>
        public void Quit()
        {
            if (!Active) return;
            Clear();
            events.Suspended = false;
        }

        void Clear()
        {
            StopPilot();
            for (int i = 0; i < pool.Length; i++)
                if (pool[i] != null) pool[i].gameObject.SetActive(false);
            foreach (GameObject o in routeObjects) o.SetActive(false);
            racers.Clear();
            standings.Clear();
            onRoad.Clear();
            PoliceRace = false;
            player = null;
            car.Body.constraints = RigidbodyConstraints.None;
            input.Locked = false;
            State = RaceState.Idle;
            finishCount = 0;
            resultShown = WrongWay = PlayerIsLast = NewRecord = false;
            PlayerPosition = Medal = 0;
            wrongWayTime = slowTime = searchIn = 0f;
            ResultsVersion++;
        }

        // ---------------------------------------------------------------- simulation

        void FixedUpdate()
        {
            if (State == RaceState.Idle) { FindMarker(); return; }
            float dt = Time.fixedDeltaTime;
            if (State == RaceState.Countdown)
            {
                int before = Mathf.CeilToInt(Countdown);
                Countdown -= dt;
                if (Countdown > 0f)
                {
                    if (Mathf.CeilToInt(Countdown) != before) events.Sound(Cue.Countdown);
                    return;
                }
                State = RaceState.Running;
                foreach (Racer r in racers) r.car.Body.constraints = RigidbodyConstraints.None;
                input.Locked = false;
                events.Sound(Cue.Go);
                return;
            }

            RaceTime += dt;
            for (int i = 0; i < racers.Count; i++)
                if (racers[i].active) Track(racers[i], dt);
            Sort();
            if (CatchUpEnabled) Balance();
            if (Mode == RaceMode.Elimination && State == RaceState.Running) Eliminate(dt);
            if (player != null)
            {
                TrackWrongWay(dt);
                if (State == RaceState.Finished && !resultShown) SettlePlayer(dt);
            }
        }

        void FindMarker()
        {
            Offered = -1;
            if (events.Suspended || events.Offered != null || events.ActiveSprint != null) return;
            Vector3 p = car.Body.position;
            for (int i = 0; i < markers.Length; i++)
                if ((p - markers[i].position).sqrMagnitude < MarkerRadius * MarkerRadius) Offered = i;
        }

        void Track(Racer r, float dt)
        {
            Vector3 position = r.car.Body.position;
            if (position.y < FallHeight) { PutOnRoute(r); if (r.driver != null) r.driver.CountReset(); return; }
            bool jumped = (position - r.previous).sqrMagnitude > 8f * 8f;    // a reset or another recovery
            r.previous = position;

            float s = Route.Nearest(position, r.s, jumped ? 60f : 16f, out float lateral);
            float limit = Route.HalfWidthAt(s) + 6f;
            float before = r.progress;
            if (Mathf.Abs(lateral) <= limit)
            {
                r.progress += Route.Delta(r.s, s);
                r.s = s;
            }
            r.lateral = lateral;

            // The player may have cut through or come back somewhere else on the route.
            if (r.isPlayer && Mathf.Abs(lateral) > Route.HalfWidthAt(r.s) + 3f && (searchIn -= dt) <= 0f)
            {
                searchIn = 0.25f;
                float found = Route.NearestAnywhere(position, out float off);
                if (Mathf.Abs(off) <= Route.HalfWidthAt(found))
                {
                    float there = r.progress + Route.Delta(r.s, found);
                    if (there <= NextCheckpoint(r) + MissedMargin) { r.progress = there; r.s = found; r.lateral = off; }
                    else r.missed = true;
                }
            }
            if (r.finished) return;

            int total = Route.checkpoints.Length * (Route.closed ? Route.laps : 1);
            float next = NextCheckpoint(r);
            if (r.progress >= next)
            {
                if (r.progress <= next + MissedMargin && Mathf.Abs(r.lateral) <= Route.HalfWidthAt(r.s) + 4f)
                {
                    r.checkpoints++;
                    r.missed = false;
                    if (r.checkpoints == total)
                    {
                        float t = Mathf.InverseLerp(before, r.progress, next);
                        FinishCar(r, RaceTime - dt * (1f - t));
                    }
                    else if (r.isPlayer) events.Sound(Cue.Checkpoint);
                }
                else r.missed = true;
            }
            if (r.missed && !r.isPlayer)
            {
                // A rival never drives back for a checkpoint: it is put on the road just before it.
                float back = r.progress - (next - 10f);
                r.progress -= back;
                r.s = Route.Wrap(r.s - back);
                r.missed = false;
                PutOnRoute(r);
                r.driver.CountReset();
            }

            while (r.passed < GapSlots && r.progress >= r.passed * GapStep) r.passTime[r.passed++] = RaceTime;
        }

        /// <summary>Distance from the start line to the next checkpoint this car has to pass.</summary>
        float NextCheckpoint(Racer r)
        {
            int n = Route.checkpoints.Length;
            return r.checkpoints / n * Route.lapLength + Route.checkpoints[r.checkpoints % n];
        }

        void FinishCar(Racer r, float time)
        {
            r.finished = true;
            r.finishTime = time;
            r.finishOrder = finishCount++;
            ResultsVersion++;
            if (r.isPlayer) EndForPlayer();
        }

#if UNITY_EDITOR
        /// <summary>Tests: moves the whole field on along the route, keeping the checkpoint count right.</summary>
        public void Warp(float distance)
        {
            int n = Route.checkpoints.Length;
            foreach (Racer r in racers)
            {
                if (!r.active) continue;
                r.progress += distance;
                r.s = Route.Wrap(r.s + distance);
                int lap = Mathf.FloorToInt(Mathf.Max(0f, r.progress) / Route.lapLength);
                r.checkpoints = lap * n;
                foreach (float at in Route.checkpoints)
                    if (lap * Route.lapLength + at <= r.progress) r.checkpoints++;
                PutOnRoute(r);
            }
        }
#endif

        /// <summary>Puts a car back on the road where it had got to, clear of the others.</summary>
        public void PutOnRoute(Racer r)
        {
            float s = r.s;
            float lateral = 0f;
            for (int attempt = 0; attempt < 6; attempt++)
            {
                lateral = Route.LineAt(s);
                Vector3 p = Route.Point(s, lateral);
                bool clear = true;
                foreach (Racer other in onRoad)
                    if (other != r && other.active && (other.car.Body.position - p).sqrMagnitude < 49f) clear = false;
                if (clear) break;
                s = Route.Wrap(s - 9f);
            }
            r.progress += Route.Delta(r.s, s);
            r.s = s;
            r.lateral = lateral;
            r.car.Teleport(Route.Point(s, lateral) + Vector3.up * 0.3f, Quaternion.LookRotation(Route.Direction(s)));
            r.previous = r.car.Body.position;
        }

        public bool PlayerCanSee(VehicleController other)
        {
            Vector3 p = other.Body.position + Vector3.up * 0.7f;
            if ((p - view.transform.position).sqrMagnitude > 350f * 350f) return false;
            GeometryUtility.CalculateFrustumPlanes(view, frustum);
            return GeometryUtility.TestPlanesAABB(frustum, new Bounds(p, new Vector3(4f, 2f, 4f)));
        }

        /// <summary>A little more or less engine for rivals far behind or ahead of the player.</summary>
        void Balance()
        {
            if (player == null) return;
            foreach (Racer r in racers)
                if (!r.isPlayer)
                    r.car.PowerScale = 1f + CatchUp * Mathf.Clamp((player.progress - r.progress) / 150f, -1f, 1f);
        }

        void Eliminate(float dt)
        {
            EliminationIn -= dt;
            Racer last = null;
            int running = 0;
            foreach (Racer r in standings)
                if (r.active && !r.finished) { last = r; running++; }
            PlayerIsLast = last != null && last == player;
            if (EliminationIn > 0f || running < 2) return;

            last.eliminated = true;
            last.active = false;
            last.eliminatedAt = RaceTime;
            ResultsVersion++;
            EliminationIn = EliminationSeconds;
            if (last.isPlayer) { Sort(); EndForPlayer(); return; }

            last.rival.gameObject.SetActive(false);
            events.Sound(Cue.Checkpoint);
            if (running == 2)
                foreach (Racer r in standings)
                    if (r.active && !r.finished) { FinishCar(r, RaceTime); break; }
        }

        void EndForPlayer()
        {
            Sort();
            State = RaceState.Finished;
            PlayerIsLast = WrongWay = false;
            PlayerPosition = standings.IndexOf(player) + 1;
            Medal = PlayerPosition <= 3 ? 4 - PlayerPosition : 0;
            float time = player.finished ? player.finishTime : player.eliminatedAt;
            NewRecord = events.Records.SubmitRace(RecordId(Route, Mode, Difficulty, PoliceRace), PlayerPosition, time);
            events.Sound(NewRecord ? Cue.Record : Cue.Star);
            slowTime = 0f;
            if (!AutoDrive) StartPilot();    // takes the car off the line while it slows down
            ResultsVersion++;
        }

        /// <summary>Lets the car roll off the finish line, then asks for the result screen.</summary>
        void SettlePlayer(float dt)
        {
            slowTime += dt;
            if (slowTime < 1f || (slowTime < 5f && car.Speed > 8f)) return;
            resultShown = true;
            if (!AutoDrive) StopPilot();
            ResultReady?.Invoke();
        }

        void TrackWrongWay(float dt)
        {
            Vector3 v = car.Body.linearVelocity;
            bool wrong = State == RaceState.Running && car.Speed > 5f
                         && Vector3.Dot(v, Route.Direction(player.s)) < -0.5f * car.Speed;
            wrongWayTime = wrong ? wrongWayTime + dt : 0f;
            WrongWay = wrongWayTime > 1f;
        }

        // ---------------------------------------------------------------- order

        static int Group(Racer r) => r.finished ? 0 : r.eliminated ? 2 : 1;

        static int Compare(Racer a, Racer b)
        {
            int g = Group(a) - Group(b);
            if (g != 0) return g;
            if (a.finished) return a.finishTime.CompareTo(b.finishTime);
            if (a.eliminated) return b.eliminatedAt.CompareTo(a.eliminatedAt);
            return b.progress.CompareTo(a.progress);
        }

        /// <summary>Insertion sort: the order hardly changes between steps and nothing is allocated.</summary>
        void Sort()
        {
            for (int i = 1; i < standings.Count; i++)
            {
                Racer r = standings[i];
                int k = i - 1;
                while (k >= 0 && Compare(standings[k], r) > 0) { standings[k + 1] = standings[k]; k--; }
                standings[k + 1] = r;
            }
            if (player != null && State != RaceState.Finished) PlayerPosition = standings.IndexOf(player) + 1;
        }

        /// <summary>Seconds to the car in front (step -1) or behind (+1); negative if there is none.</summary>
        public float Gap(int step)
        {
            if (player == null) return -1f;
            int at = standings.IndexOf(player) + step;
            if (at < 0 || at >= standings.Count) return -1f;
            Racer other = standings[at];
            if (other.eliminated) return -1f;
            Racer front = step < 0 ? other : player, back = step < 0 ? player : other;
            int slot = back.passed - 1;
            if (slot < 0 || front.passed <= slot) return -1f;
            // How long ago the car in front was where the one behind is now.
            return Mathf.Max(0f, RaceTime - front.passTime[slot]);
        }
    }
}

using System;
using System.Collections.Generic;
using Redline.Racing;
using Redline.Vehicle;
using UnityEngine;
using UnityEngine.InputSystem;

namespace Redline.Events
{
    public enum DriftKind { Tandem, Battle }
    public enum DriftState { Idle, Countdown, Running, Waiting, Finished }

    /// <summary>One car of a drift event and its line of the ranking.</summary>
    public class DriftEntry
    {
        public string name;
        public Color colour;
        public bool isPlayer, started, done, bonus;
        public float score, goAt, stuck;
        public int rival;
        public VehicleController car;
        public DriftDriver driver;               // null for a player who drives themselves
        public SkidmarkRenderer marks;
        public readonly DriftRun run = new DriftRun();
    }

    /// <summary>
    /// Tandem Drift (the player and one rival side by side) and Drift Battle (the player and all five rivals on the
    /// road, starting in pairs) along a route. Every car is driven, and every score comes from the same rules as
    /// the drift zones. The HUD and menu only read.
    /// </summary>
    public class DriftEventManager : MonoBehaviour
    {
        const float CountdownSeconds = 3f;
        const float QuitHold = 0.8f;
        const float StartBehind = 6f;            // metres before the start line
        const float PairBack = 9f, PairGap = 2.5f;
        const float GridSide = 2.7f;
        const float TandemRange = 10f;
        public const float TandemBonus = 1.5f;
        const float WaitForRivals = 45f;         // seconds after the player has finished
        const float FallHeight = -2f;

        [SerializeField] EventManager events;
        [SerializeField] RaceManager races;
        [SerializeField] DriftEventData[] list;
        [SerializeField] RivalCar rivalPrefab;

        readonly DriftEntry[] pool = new DriftEntry[5];
        readonly DriftEntry player = new DriftEntry { name = "You", isPlayer = true, colour = new Color(0.25f, 1f, 0.45f) };
        readonly List<DriftEntry> field = new List<DriftEntry>(6);
        readonly DriftEntry[] ranking = new DriftEntry[6];
        List<DriftCorner>[] corners;
        VehicleController car;
        VehicleInput input;
        DriftDriver pilot;
        InputAction restart;
        float restartHeld, settle, waited;
        bool resultShown;

        public IReadOnlyList<DriftEventData> Events => list;
        public DriftScorer Scorer => player.run.scorer;
        public DriftState State { get; private set; }
        public DriftKind Kind { get; private set; }
        public Difficulty Difficulty { get; private set; }
        public int Index { get; private set; }
        /// <summary>The chosen rival of a Tandem Drift, in DriverStyle order.</summary>
        public int Rival { get; private set; }
        public DriftEventData Data => list[Index];
        public float Countdown { get; private set; }
        public float RunTime { get; private set; }
        public float TimeLeft => Mathf.Max(0f, Data.timeLimit - player.run.Time);
        /// <summary>Metres from the start line.</summary>
        public float Progress => player.run.Progress;
        public bool Missed => player.run.Missed;
        public float Total => player.run.Total;
        public bool ReachedFinish { get; private set; }
        /// <summary>The player and a rival are drifting side by side now.</summary>
        public bool TandemActive => player.bonus;
        /// <summary>Best first.</summary>
        public DriftEntry[] Ranking => ranking;
        public int Entries => field.Count;
        /// <summary>The cars of this event, the player first.</summary>
        public IReadOnlyList<DriftEntry> Field => field;
        public int Position { get; private set; }
        public int Stars { get; private set; }
        public bool NewRecord { get; private set; }
        public bool Active => State != DriftState.Idle;
        /// <summary>Times a stuck rival had to be put back on the road, for the tests.</summary>
        public int RivalResets { get; private set; }
        /// <summary>Tests: the computer drives the player's car too.</summary>
        public bool AutoDrive { get; set; }

        public event Action ResultReady;

        public static string RecordId(DriftEventData data, DriftKind kind, Difficulty difficulty) =>
            $"{(kind == DriftKind.Tandem ? "drifttandem" : "driftbattle")}_{data.id}_{difficulty}".ToLowerInvariant();

        void Awake() => EnsureInitialised();

        void EnsureInitialised()
        {
            car = events.Car;
            input = events.Input;
            if (corners == null)
            {
                corners = new List<DriftCorner>[list.Length];
                for (int i = 0; i < list.Length; i++) corners[i] = DriftDriver.FindCorners(list[i].route);
            }
            if (restart != null) return;
            restart = new InputAction("DriftRestart", InputActionType.Button);
            restart.AddBinding("<Keyboard>/backspace");
            restart.AddBinding("<Gamepad>/select");
        }

        public IReadOnlyList<DriftCorner> Corners(int route) => corners[route];

        void OnEnable()
        {
            EnsureInitialised();
            restart.Enable();
        }

        void OnDisable() => restart.Disable();
        void OnDestroy() => restart?.Dispose();

        void Update()
        {
            if (!Active || State == DriftState.Finished || input.Blocked) return;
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

        public void Begin(int index, DriftKind kind, Difficulty difficulty, int rival = 0)
        {
            EnsureInitialised();
            Quit();
            Index = index;
            Kind = kind;
            Difficulty = difficulty;
            Rival = rival;
            events.Abandon();
            events.Suspended = true;
            if (Data.barriers >= 0) races.ShowBarriers(Data.barriers, true);

            player.car = car;
            player.driver = null;
            field.Add(player);
            if (kind == DriftKind.Tandem) field.Add(RivalEntry(rival));
            else
                for (int i = 0; i < pool.Length; i++) field.Add(RivalEntry(i));

            RaceRouteData route = Data.route;
            for (int i = 0; i < field.Count; i++)
            {
                DriftEntry e = field[i];
                int pair = i / 2;
                float back = StartBehind + PairBack * pair;
                float s = route.Wrap(route.startS - back);
                float side = i % 2 == 0 ? -GridSide : GridSide;
                e.car.Teleport(route.Point(s, side) + Vector3.up * 0.1f, Quaternion.LookRotation(route.Direction(s)));
                e.car.Body.constraints = RigidbodyConstraints.FreezePositionX | RigidbodyConstraints.FreezePositionZ;
                e.goAt = pair * PairGap;
                e.started = e.done = e.bonus = false;
                e.score = e.stuck = 0f;
                e.run.Start(e.car, route, corners[index], events.Map);
                ranking[i] = e;
            }
            input.Locked = true;

            RunTime = settle = waited = 0f;
            RivalResets = 0;
            ReachedFinish = NewRecord = resultShown = false;
            Position = Stars = 0;
            State = DriftState.Countdown;
            Countdown = CountdownSeconds;
            events.Sound(Cue.Countdown);
        }

        DriftEntry RivalEntry(int i)
        {
            DriftEntry e = pool[i];
            if (e == null)
            {
                RivalCar made = Instantiate(rivalPrefab, transform);
                made.name = "Drift Rival " + DriverStyle.All[i].name;
                e = pool[i] = new DriftEntry
                {
                    name = DriverStyle.All[i].name, colour = DriverStyle.All[i].colour, rival = i, car = made.car,
                    driver = made.GetComponent<DriftDriver>(), marks = made.GetComponent<SkidmarkRenderer>()
                };
            }
            e.car.gameObject.SetActive(true);
            e.car.GetComponent<RivalCar>().ApplyColour(e.colour);
            e.car.GetComponent<RivalDriver>().enabled = false;
            e.car.PowerScale = 1f;
            return e;
        }

        /// <summary>Sets a computer driver off from where its car is, with this route's trained genes.</summary>
        void StartDriver(DriftEntry e, DriftDriver driver, int style, Difficulty level)
        {
            float[] genes = Data.drivers.Genes(style, corners[Index], out _);
            driver.Begin(Data.route, corners[Index], genes, e.run.Progress);
            Data.drivers.Apply(driver, level);
            driver.Others.Clear();
            foreach (DriftEntry other in field)
                if (other != e) driver.Others.Add(other.car);
            driver.Partner = Kind == DriftKind.Tandem && !e.isPlayer ? car : null;
        }

        public void Restart()
        {
            if (Active) Begin(Index, Kind, Difficulty, Rival);
        }

        /// <summary>Leaves the event where the car is, puts the rivals away and lets the other events run again.</summary>
        public void Quit()
        {
            if (!Active) return;
            if (Data.barriers >= 0) races.ShowBarriers(Data.barriers, false);
            if (pilot != null) pilot.Stop();
            if (State == DriftState.Finished || State == DriftState.Waiting) input.ClearOverride();
            foreach (DriftEntry e in pool)
            {
                if (e == null) continue;
                e.driver.Stop();
                e.marks.Clear();
                e.car.gameObject.SetActive(false);
            }
            field.Clear();
            Array.Clear(ranking, 0, ranking.Length);
            player.bonus = false;
            State = DriftState.Idle;
            car.Body.constraints = RigidbodyConstraints.None;
            input.Locked = false;
            events.Suspended = false;
        }

        // ---------------------------------------------------------------- simulation

        void FixedUpdate()
        {
            if (!Active) return;
            float dt = Time.fixedDeltaTime;
            if (State == DriftState.Countdown)
            {
                int before = Mathf.CeilToInt(Countdown);
                Countdown -= dt;
                if (Countdown > 0f)
                {
                    if (Mathf.CeilToInt(Countdown) != before) events.Sound(Cue.Countdown);
                    return;
                }
                State = DriftState.Running;
                events.Sound(Cue.Go);
                Release();
                return;
            }
            if (State == DriftState.Finished) { Settle(dt); return; }

            RunTime += dt;
            Release();
            Tandem();
            bool waiting = false;
            foreach (DriftEntry e in field)
            {
                if (!e.started) { waiting |= !e.done; continue; }
                if (e.done) { e.score = e.run.Total; continue; }
                e.run.Step(dt, e.bonus ? TandemBonus : 1f);
                if (!e.isPlayer) Watch(e, dt);
                e.score = e.run.Total;
                if (e.run.Finished || e.run.Time >= Data.timeLimit) Done(e);
                else waiting = true;
            }
            Rank();

            if (State == DriftState.Running && player.done)
            {
                State = DriftState.Waiting;
                if (pilot != null) pilot.Stop();
                events.Sound(Cue.Checkpoint);
            }
            if (State != DriftState.Waiting) return;
            Brake();
            waited += dt;
            if (!waiting || waited > WaitForRivals) Finish();
        }

        /// <summary>Lets each pair go when its moment has come.</summary>
        void Release()
        {
            foreach (DriftEntry e in field)
            {
                if (e.started || RunTime < e.goAt) continue;
                e.started = true;
                e.car.Body.constraints = RigidbodyConstraints.None;
                if (e.isPlayer)
                {
                    input.Locked = false;
                    if (!AutoDrive) continue;
                    if (pilot == null && !car.TryGetComponent(out pilot)) pilot = car.gameObject.AddComponent<DriftDriver>();
                    pilot.Bind(car, input);
                    StartDriver(e, pilot, 3, Difficulty.Easy);
                    // The stand-in drives the player's own car, which nobody trained on: it takes things easier.
                    pilot.SpeedScale = 0.82f;
                }
                else StartDriver(e, e.driver, e.rival, Difficulty);
            }
        }

        /// <summary>Who is drifting side by side, and the pace the tandem partner keeps to stay there.</summary>
        void Tandem()
        {
            player.bonus = false;
            for (int i = 1; i < field.Count; i++)
            {
                DriftEntry e = field[i];
                e.bonus = e.started && !e.done && player.started && !player.done && e.run.Drifting && player.run.Drifting
                          && (e.car.Body.position - car.Body.position).sqrMagnitude < TandemRange * TandemRange;
                player.bonus |= e.bonus;
            }
            if (Kind != DriftKind.Tandem || !field[1].started) return;
            DriftEntry partner = field[1];
            float gap = player.run.Progress - partner.run.Progress;     // positive: the player is ahead
            partner.driver.Pace = player.done ? 1f : Mathf.Clamp(1f + gap * 0.008f, 0.82f, 1.12f);
            partner.driver.SpeedCap = !player.done && gap < -9f ? Mathf.Max(11f, car.Speed + (gap + 5f) * 0.4f) : 100f;
        }

        /// <summary>A rival that cannot get going again is put back on the road, out of sight if possible.</summary>
        void Watch(DriftEntry e, float dt)
        {
            e.stuck = e.car.Speed < 1.5f ? e.stuck + dt : 0f;
            bool fallen = e.car.Body.position.y < FallHeight;
            if (!fallen && (e.stuck < 8f || (e.stuck < 16f && races.PlayerCanSee(e.car)))) return;
            RaceRouteData route = Data.route;
            float progress = e.run.Progress;
            float s = route.Wrap(route.startS + progress);
            e.car.Teleport(route.At(s) + Vector3.up * 0.3f, Quaternion.LookRotation(route.Direction(s)));
            e.run.Jump(progress);
            StartDriver(e, e.driver, e.rival, Difficulty);
            e.stuck = 0f;
            RivalResets++;
        }

        void Done(DriftEntry e)
        {
            e.done = true;
            e.bonus = false;
            e.run.scorer.Bank();
            e.score = e.run.Total;
            if (e.isPlayer) ReachedFinish = e.run.Finished;
            else e.driver.Park = true;
        }

        /// <summary>Insertion sort: nothing is allocated. The player wins a tie.</summary>
        void Rank()
        {
            for (int i = 1; i < field.Count; i++)
            {
                DriftEntry e = ranking[i];
                int k = i - 1;
                while (k >= 0 && (ranking[k].score < e.score || (ranking[k].score == e.score && e.isPlayer)))
                { ranking[k + 1] = ranking[k]; k--; }
                ranking[k + 1] = e;
            }
            for (int i = 0; i < field.Count; i++)
                if (ranking[i].isPlayer) Position = i + 1;
        }

        void Finish()
        {
            foreach (DriftEntry e in field)
                if (!e.done) Done(e);
            Rank();
            State = DriftState.Finished;
            float points = Total;
            Stars = Kind == DriftKind.Tandem ? Data.Stars(points) : Position <= 3 ? 4 - Position : 0;
            NewRecord = points > 0f && events.Records.Submit(RecordId(Data, Kind, Difficulty), points, Stars, false);
            events.Sound(NewRecord ? Cue.Record : Cue.Star);
        }

        /// <summary>Takes the player's car off the line after the flag.</summary>
        void Brake()
        {
            bool stopped = car.Speed < 3f;
            input.SetOverride(0f, stopped ? 0f : 0.5f, 0f, stopped);
        }

        void Settle(float dt)
        {
            if (resultShown) return;
            settle += dt;
            Brake();
            if (settle < 1.5f) return;
            resultShown = true;
            ResultReady?.Invoke();
        }
    }
}

using System;
using Redline.Racing;
using Redline.Vehicle;
using UnityEngine;
using UnityEngine.InputSystem;

namespace Redline.Events
{
    public enum DriftKind { Run, Battle }
    public enum DriftState { Idle, Countdown, Running, Finished }

    /// <summary>One line of the battle ranking.</summary>
    public class DriftEntry
    {
        public string name;
        public Color colour;
        public bool isPlayer;
        public float target, score;
    }

    /// <summary>
    /// Drift Run (alone, for stars) and Drift Battle (against the rivals' scores, who do not drive) along a route,
    /// scored by the same rules as the drift zones. The HUD and menu only read.
    /// </summary>
    public class DriftEventManager : MonoBehaviour
    {
        const float CountdownSeconds = 3f;
        const float QuitHold = 0.8f;
        const float StartBehind = 6f;          // metres before the start line
        const float JumpAhead = 60f;           // furthest a car off the route may rejoin ahead of where it left

        [SerializeField] EventManager events;
        [SerializeField] RaceManager races;
        [SerializeField] DriftEventData[] list;

        readonly DriftScorer scorer = new DriftScorer();
        readonly DriftEntry[] ranking = new DriftEntry[6];
        VehicleController car;
        VehicleInput input;
        CarContacts contacts;
        InputAction restart;
        Vector3 previous;
        float restartHeld, sinceCheck, routeS, settle;
        int seenHits;
        bool offRoad, resultShown;

        public System.Collections.Generic.IReadOnlyList<DriftEventData> Events => list;
        public DriftScorer Scorer => scorer;
        public DriftState State { get; private set; }
        public DriftKind Kind { get; private set; }
        public Difficulty Difficulty { get; private set; }
        public int Index { get; private set; }
        public DriftEventData Data => list[Index];
        public float Countdown { get; private set; }
        public float RunTime { get; private set; }
        public float TimeLeft => Mathf.Max(0f, Data.timeLimit - RunTime);
        /// <summary>Metres from the start line.</summary>
        public float Progress { get; private set; }
        public bool Missed { get; private set; }
        public float Total => Mathf.Round(scorer.Banked + scorer.Current);
        public bool ReachedFinish { get; private set; }
        /// <summary>Best first; only the player in a Drift Run.</summary>
        public DriftEntry[] Ranking => ranking;
        public int Entries { get; private set; }
        public int Position { get; private set; }
        public int Stars { get; private set; }
        public bool NewRecord { get; private set; }
        public bool Active => State != DriftState.Idle;

        public event Action ResultReady;

        public static string RecordId(DriftEventData data, DriftKind kind, Difficulty difficulty) =>
            (kind == DriftKind.Run ? $"driftrun_{data.id}" : $"driftbattle_{data.id}_{difficulty}").ToLowerInvariant();

        void Awake() => EnsureInitialised();

        void EnsureInitialised()
        {
            car = events.Car;
            input = events.Input;
            if (ranking[0] == null)
                for (int i = 0; i < ranking.Length; i++) ranking[i] = new DriftEntry();
            if (restart != null) return;
            restart = new InputAction("DriftRestart", InputActionType.Button);
            restart.AddBinding("<Keyboard>/backspace");
            restart.AddBinding("<Gamepad>/select");
        }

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

        public void Begin(int index, DriftKind kind, Difficulty difficulty)
        {
            Quit();
            Index = index;
            Kind = kind;
            Difficulty = difficulty;
            events.Abandon();
            events.Suspended = true;
            if (Data.barriers >= 0) races.ShowBarriers(Data.barriers, true);
            if (contacts == null && !car.TryGetComponent(out contacts)) contacts = car.gameObject.AddComponent<CarContacts>();

            RaceRouteData route = Data.route;
            routeS = route.Wrap(route.startS - StartBehind);
            Progress = -StartBehind;
            car.Teleport(route.Point(routeS, 0f) + Vector3.up * 0.1f, Quaternion.LookRotation(route.Direction(routeS)));
            car.Body.constraints = RigidbodyConstraints.FreezePositionX | RigidbodyConstraints.FreezePositionZ;
            input.Locked = true;
            previous = car.Body.position;

            scorer.Reset();
            RunTime = 0f;
            sinceCheck = 1f;
            settle = 0f;
            seenHits = contacts.Hits;
            Missed = ReachedFinish = NewRecord = resultShown = offRoad = false;
            Position = Stars = 0;
            FillRanking();
            State = DriftState.Countdown;
            Countdown = CountdownSeconds;
            events.Sound(Cue.Countdown);
        }

        public void Restart()
        {
            if (Active) Begin(Index, Kind, Difficulty);
        }

        /// <summary>Leaves the event where the car is and lets the other events run again.</summary>
        public void Quit()
        {
            if (!Active) return;
            if (Data.barriers >= 0) races.ShowBarriers(Data.barriers, false);
            if (State == DriftState.Finished) input.ClearOverride();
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
                car.Body.constraints = RigidbodyConstraints.None;
                input.Locked = false;
                seenHits = contacts.Hits;
                events.Sound(Cue.Go);
                return;
            }
            if (State == DriftState.Finished) { Settle(dt); return; }

            RunTime += dt;
            Vector3 position = car.Body.position;
            // A reset or a fall recovery moves the car without it having drifted there.
            bool jumped = (position - previous).sqrMagnitude > 8f * 8f;
            if (jumped) { scorer.Lose(); sinceCheck = 1f; }
            previous = position;
            Track(position, jumped);

            sinceCheck += dt;
            if (sinceCheck >= 0.1f)
            {
                sinceCheck = 0f;
                float outside = events.Map.OffRoad(position);
                offRoad = outside > 0f;
                if (outside > DriftRules.Shoulder) scorer.Lose();
            }
            DriftRules.Step(scorer, car, dt, contacts.Hits != seenHits, offRoad);
            seenHits = contacts.Hits;
            Rank(Mathf.Clamp01(RunTime / Data.referenceTime));

            if (Progress >= Data.route.lapLength) Finish(true);
            else if (RunTime >= Data.timeLimit) Finish(false);
        }

        /// <summary>How far along the route the car is; cutting across it does not count.</summary>
        void Track(Vector3 position, bool jumped)
        {
            RaceRouteData route = Data.route;
            float s = route.Nearest(position, routeS, jumped ? 60f : 16f, out float lateral);
            if (Mathf.Abs(lateral) <= route.HalfWidthAt(s) + 6f)
            {
                Progress += route.Delta(routeS, s);
                routeS = s;
                Missed = false;
                return;
            }
            float found = route.NearestAnywhere(position, out float off);
            if (Mathf.Abs(off) > route.HalfWidthAt(found)) return;
            float ahead = route.Delta(routeS, found);
            if (ahead <= JumpAhead) { Progress += ahead; routeS = found; }
            else Missed = true;
        }

        void FillRanking()
        {
            Entries = Kind == DriftKind.Battle ? 6 : 1;
            DriftEntry you = ranking[0];
            you.name = "You";
            you.colour = new Color(0.25f, 1f, 0.45f);
            you.isPlayer = true;
            you.score = you.target = 0f;
            for (int i = 1; i < ranking.Length; i++)
            {
                DriftStyleName(ranking[i], i - 1);
                ranking[i].score = 0f;
                ranking[i].target = Data.Target(i - 1, Difficulty);
            }
        }

        static void DriftStyleName(DriftEntry entry, int rival)
        {
            entry.name = DriverStyle.All[rival].name;
            entry.colour = DriverStyle.All[rival].colour;
            entry.isPlayer = false;
        }

        /// <summary>The rivals' scores grow in steps, like drifts being banked, up to their targets at p = 1.</summary>
        void Rank(float p)
        {
            const float steps = 14f;
            for (int i = 0; i < Entries; i++)
            {
                DriftEntry e = ranking[i];
                if (e.isPlayer) { e.score = Total; continue; }
                float x = Mathf.Pow(p, 0.85f + 0.3f * (e.target % 7f) / 7f) * steps;
                float whole = Mathf.Floor(x);
                float share = p >= 1f ? 1f : (whole + Mathf.SmoothStep(0f, 1f, (x - whole) * 2.5f)) / steps;
                e.score = Mathf.Round(e.target * share / 10f) * 10f;
            }
            // Insertion sort: nothing is allocated. The player wins a tie.
            for (int i = 1; i < Entries; i++)
            {
                DriftEntry e = ranking[i];
                int k = i - 1;
                while (k >= 0 && (ranking[k].score < e.score || (ranking[k].score == e.score && e.isPlayer)))
                { ranking[k + 1] = ranking[k]; k--; }
                ranking[k + 1] = e;
            }
            for (int i = 0; i < Entries; i++)
                if (ranking[i].isPlayer) Position = i + 1;
        }

        void Finish(bool reached)
        {
            ReachedFinish = reached;
            scorer.Bank();
            Rank(1f);
            State = DriftState.Finished;
            float points = Total;
            Stars = Kind == DriftKind.Run ? Data.Stars(points) : Position <= 3 ? 4 - Position : 0;
            NewRecord = points > 0f && events.Records.Submit(RecordId(Data, Kind, Difficulty), points, Stars, false);
            events.Sound(NewRecord ? Cue.Record : Cue.Star);
            input.SetOverride(0f, 0.5f, 0f, false);    // takes the car off the line
        }

        void Settle(float dt)
        {
            if (resultShown) return;
            settle += dt;
            bool stopped = car.Speed < 3f;
            input.SetOverride(0f, stopped ? 0f : 0.5f, 0f, stopped);
            if (settle < 1.5f) return;
            resultShown = true;
            ResultReady?.Invoke();
        }
    }
}

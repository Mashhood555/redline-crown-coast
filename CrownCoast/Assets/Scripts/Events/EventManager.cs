using System;
using Redline.Vehicle;
using UnityEngine;
using UnityEngine.InputSystem;

namespace Redline.Events
{
    public enum SprintState { Idle, Countdown, Running }
    public enum Cue { Countdown, Go, Checkpoint, Star, Record }

    public struct EventResult
    {
        public string title, value;
        public int stars;        // for a sprint: the medal, 1 bronze to 3 gold
        public bool isSprint, newRecord;
        public float number;     // km/h, points or seconds
    }

    /// <summary>Runs the speed traps, drift zones and sprints, and keeps the records. The HUD only reads from here.</summary>
    public class EventManager : MonoBehaviour
    {
        const float CountdownSeconds = 3f;
        const float MissedMargin = 40f;       // metres past a checkpoint before the arrow points back
        const float Shoulder = 1.5f;
        const float QuitHold = 0.8f;

        [SerializeField] VehicleController car;
        [SerializeField] VehicleInput input;
        [SerializeField] RoadMap map;
        [SerializeField] SpeedTrap[] traps;
        [SerializeField] DriftZone[] zones;
        [SerializeField] Sprint[] sprints;

        readonly DriftScorer scorer = new DriftScorer();
        InputAction interact, restart;
        CarContacts contacts;
        SaveData records;
        Vector3 previous;
        float previousKmh, restartHeld, routeDistance, routeS, sinceCheck;
        int seenHits;
        bool offRoad;
        float routeSearch = 30f;

        public VehicleController Car => car;
        public VehicleInput Input => input;
        public RoadMap Map => map;
        public SpeedTrap[] Traps => traps;
        public DriftZone[] Zones => zones;
        public Sprint[] Sprints => sprints;
        public SaveData Records => records;
        public DriftScorer Scorer => scorer;

        /// <summary>A race is on: no trap, drift zone or sprint runs or is offered.</summary>
        public bool Suspended { get; set; }
        /// <summary>A sound cue asked for by another system.</summary>
        public void Sound(Cue cue) => Sounded?.Invoke(cue);

        public DriftZone ActiveZone { get; private set; }
        public Sprint ActiveSprint { get; private set; }
        /// <summary>The sprint whose start marker the car is in.</summary>
        public Sprint Offered { get; private set; }
        public SprintState State { get; private set; }
        public float Countdown { get; private set; }
        public float RaceTime { get; private set; }
        public int NextCheckpoint { get; private set; }
        public bool Missed { get; private set; }
        /// <summary>Difference to the best run at the last checkpoint; NaN until there is one.</summary>
        public float Split { get; private set; } = float.NaN;

        public event Action<EventResult> Finished;
        public event Action<Cue> Sounded;

        float[] splits = new float[0], bestSplits;
        /// <summary>Checkpoint times of the best run, kept in the save file.</summary>
        public float[] BestSplits => bestSplits;

        void Awake()
        {
            EnsureInitialised();
            foreach (Sprint sprint in sprints) sprint.ShowBeacon(-1);
        }

        /// <summary>Also after a script reload in Play Mode, which loses this state and does not run Awake again.</summary>
        void EnsureInitialised()
        {
            if (records == null) records = new SaveData(SaveData.DefaultPath);
            if (contacts == null && !car.TryGetComponent(out contacts)) contacts = car.gameObject.AddComponent<CarContacts>();
            if (interact != null) return;
            interact = new InputAction("Interact", InputActionType.Button);
            interact.AddBinding("<Keyboard>/e");
            interact.AddBinding("<Gamepad>/buttonWest");
            restart = new InputAction("Restart", InputActionType.Button);
            restart.AddBinding("<Keyboard>/backspace");
            restart.AddBinding("<Gamepad>/select");
        }

        void OnEnable()
        {
            EnsureInitialised();
            interact.Enable();
            restart.Enable();
            // The transform, not the Rigidbody property: the car's own Awake may not have run yet.
            previous = car.transform.position;
        }

        void OnDisable()
        {
            interact.Disable();
            restart.Disable();
        }

        void OnDestroy()
        {
            interact.Dispose();
            restart.Dispose();
        }

        /// <summary>Tests and development checks use their own file.</summary>
        public void UseRecords(string path) => records = new SaveData(path);

        void Update()
        {
            if (input.Blocked || Suspended) return;   // a menu is open, or a race is on
            if (interact.WasPressedThisFrame()) Interact();

            if (State == SprintState.Idle) { restartHeld = 0f; return; }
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

        // ---------------------------------------------------------------- sprint control

        public void Interact()
        {
            if (Offered != null && State == SprintState.Idle) Begin(Offered);
        }

        public void Restart()
        {
            if (ActiveSprint != null) Begin(ActiveSprint);
        }

        public void Quit()
        {
            if (ActiveSprint == null) return;
            ActiveSprint.ShowBeacon(-1);
            ActiveSprint = null;
            State = SprintState.Idle;
            Release();
        }

        /// <summary>Drops whatever is running without a result, before the car is moved somewhere else.</summary>
        public void Abandon()
        {
            Quit();
            ActiveZone = null;
            Offered = null;
            scorer.Reset();
        }

        public void Begin(Sprint sprint)
        {
            if (ActiveSprint != null) ActiveSprint.ShowBeacon(-1);
            ActiveSprint = sprint;
            ActiveZone = null;
            Offered = null;
            State = SprintState.Countdown;
            Countdown = CountdownSeconds;
            RaceTime = 0f;
            NextCheckpoint = 0;
            Missed = false;
            Split = float.NaN;
            splits = new float[sprint.checkpoints.Length];
            routeDistance = 0f;
            routeSearch = 30f;
            routeS = sprint.data.sStart;
            bestSplits = records.Get(sprint.data.id)?.splits;
            sprint.ShowBeacon(0);

            car.Teleport(sprint.startPoint.position, sprint.startPoint.rotation);
            previous = sprint.startPoint.position;
            car.Body.constraints = RigidbodyConstraints.FreezePositionX | RigidbodyConstraints.FreezePositionZ;
            input.Locked = true;
            Sounded?.Invoke(Cue.Countdown);
        }

        void Release()
        {
            car.Body.constraints = RigidbodyConstraints.None;
            input.Locked = false;
        }

        // ---------------------------------------------------------------- simulation

        void FixedUpdate()
        {
            if (Suspended) { previous = car.Body.position; seenHits = contacts.Hits; return; }
            Vector3 position = car.Body.position;
            float kmh = car.SpeedKmh;
            // A reset, a fall recovery or a restart moves the car without driving through anything.
            bool teleported = (position - previous).sqrMagnitude > 8f * 8f;
            if (teleported)
            {
                previous = position;
                scorer.Lose();
                if (ActiveSprint != null) routeSearch = 800f;   // find the car again along the route
            }

            if (State == SprintState.Idle)
            {
                foreach (SpeedTrap trap in traps) TickTrap(trap, position, kmh);
                TickZones(position, kmh);
                Offered = null;
                foreach (Sprint sprint in sprints)
                    if ((position - sprint.startPoint.position).sqrMagnitude < sprint.startRadius * sprint.startRadius)
                        Offered = sprint;
            }
            else
            {
                foreach (SpeedTrap trap in traps) TickTrap(trap, position, kmh);
                TickSprint(position);
            }

            previous = position;
            previousKmh = kmh;
            seenHits = contacts.Hits;
        }

        void TickTrap(SpeedTrap trap, Vector3 position, float kmh)
        {
            float speed = trap.Tick(previous, position, previousKmh, kmh);
            if (speed < 0f) return;
            int stars = trap.Stars(speed);
            bool record = records.Submit(trap.data.id, speed, stars, false);
            Report(new EventResult
            {
                title = trap.data.title, value = Units.Speed(speed), number = speed, stars = stars, newRecord = record
            });
        }

        void TickZones(Vector3 position, float kmh)
        {
            if (ActiveZone == null)
            {
                foreach (DriftZone zone in zones)
                    if (zone.Entered(previous, position) != 0)
                    {
                        ActiveZone = zone;
                        scorer.Reset();
                        sinceCheck = 1f;
                    }
                return;
            }

            // The road test scans every segment, so it runs ten times a second.
            sinceCheck += Time.fixedDeltaTime;
            if (sinceCheck >= 0.1f)
            {
                sinceCheck = 0f;
                float outside = map.OffRoad(position);
                offRoad = outside > 0f;
                if (outside > 60f) { ActiveZone = null; return; }          // driven away: no result
                if (outside > Shoulder) scorer.Lose();
            }
            int grass = 0, ground = 0;
            for (int i = 0; i < 4; i++)
            {
                if (car.WheelGrounded(i)) ground++;
                if (car.WheelGrass(i) > 0.5f) grass++;
            }
            if (contacts.Hits != seenHits || grass >= 2) scorer.Lose();
            scorer.Tick(Time.fixedDeltaTime, car.DriftAngle, kmh, ground >= 2 && grass == 0 && !offRoad);

            if (!ActiveZone.Left(previous, position)) return;
            scorer.Bank();
            DriftZone done = ActiveZone;
            ActiveZone = null;
            float points = Mathf.Round(scorer.Banked);
            if (points <= 0f) return;
            int stars = done.Stars(points);
            bool record = records.Submit(done.data.id, points, stars, false);
            Report(new EventResult
            {
                title = done.data.title, value = $"{points:F0} pts", number = points, stars = stars, newRecord = record
            });
        }

        void TickSprint(Vector3 position)
        {
            Sprint sprint = ActiveSprint;
            if (State == SprintState.Countdown)
            {
                int before = Mathf.CeilToInt(Countdown);
                Countdown -= Time.fixedDeltaTime;
                if (Countdown > 0f)
                {
                    if (Mathf.CeilToInt(Countdown) != before) Sounded?.Invoke(Cue.Countdown);
                    return;
                }
                State = SprintState.Running;
                Release();
                Sounded?.Invoke(Cue.Go);
                return;
            }

            RaceTime += Time.fixedDeltaTime;

            // How far along the route the car is, to notice a checkpoint that was driven past.
            float s = map.Nearest(position, routeS, routeSearch);
            routeSearch = 30f;
            float moved = Mathf.Repeat(s - routeS + map.Length * 0.5f, map.Length) - map.Length * 0.5f;
            routeS = s;
            routeDistance += moved;

            EventGate gate = sprint.checkpoints[NextCheckpoint];
            if (gate.Crossed(previous, position, out int direction, out float t) && direction > 0)
            {
                float at = RaceTime - Time.fixedDeltaTime * (1f - t);
                splits[NextCheckpoint] = at;
                if (bestSplits != null && bestSplits.Length == splits.Length) Split = at - bestSplits[NextCheckpoint];
                Missed = false;
                NextCheckpoint++;
                if (NextCheckpoint == sprint.checkpoints.Length) { Finish(at); return; }
                sprint.ShowBeacon(NextCheckpoint);
                Sounded?.Invoke(Cue.Checkpoint);
            }
            else Missed = routeDistance > sprint.checkpointDistances[NextCheckpoint] + MissedMargin;
        }

        void Finish(float time)
        {
            SprintData data = ActiveSprint.data;
            time = Mathf.Round(time * 100f) / 100f;
            int medal = data.Medal(time);
            bool record = records.Submit(data.id, time, medal, true, (float[])splits.Clone());
            ActiveSprint.ShowBeacon(-1);
            ActiveSprint = null;
            State = SprintState.Idle;
            Report(new EventResult
            {
                title = data.title, value = FormatTime(time), number = time, stars = medal, isSprint = true, newRecord = record
            });
        }

        void Report(EventResult result)
        {
            Finished?.Invoke(result);
            if (result.newRecord) Sounded?.Invoke(Cue.Record);
            else if (result.stars > 0) Sounded?.Invoke(Cue.Star);
        }

        public static string FormatTime(float seconds)
        {
            int hundredths = Mathf.RoundToInt(seconds * 100f);
            return $"{hundredths / 6000}:{hundredths / 100 % 60:00}.{hundredths % 100:00}";
        }
    }
}

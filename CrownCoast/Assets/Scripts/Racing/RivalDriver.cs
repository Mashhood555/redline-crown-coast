using Redline.Vehicle;
using UnityEngine;

namespace Redline.Racing
{
    public enum Difficulty { Easy, Normal, Hard }

    /// <summary>A rival's name, colour and way of driving.</summary>
    public readonly struct DriverStyle
    {
        public readonly string name;
        public readonly Color colour;
        public readonly float corner, braking, gap, mistakes, smoothness;

        DriverStyle(string name, Color colour, float corner, float braking, float gap, float mistakes, float smoothness)
        {
            this.name = name; this.colour = colour; this.corner = corner; this.braking = braking;
            this.gap = gap; this.mistakes = mistakes; this.smoothness = smoothness;
        }

        public static readonly DriverStyle[] All =
        {
            //               name      colour                          corner  brake  gap   mistakes smooth
            new DriverStyle("Vega",   new Color(0.02f, 0.16f, 0.75f), 1.03f,  1.02f, 0.6f, 1.0f, 1.0f),   // aggressive
            new DriverStyle("Kairo",  new Color(0.95f, 0.72f, 0.02f), 1.00f,  0.95f, 1.0f, 0.4f, 0.6f),   // smooth
            new DriverStyle("Nyx",    new Color(0.92f, 0.93f, 0.95f), 0.98f,  1.18f, 0.85f, 1.0f, 1.0f),  // late braker
            new DriverStyle("Marlow", new Color(0.02f, 0.42f, 0.10f), 0.985f, 1.00f, 1.3f, 0.25f, 0.8f),  // steady
            new DriverStyle("Sol",    new Color(0.95f, 0.36f, 0.01f), 1.05f,  1.08f, 0.7f, 2.0f, 1.1f),   // risky
        };
    }

    /// <summary>
    /// Drives a rival through the same VehicleInput a player uses: pure pursuit along the route's racing line, a
    /// speed plan from the bends ahead, room for the other cars, and a way back after a crash.
    /// </summary>
    [RequireComponent(typeof(VehicleController), typeof(VehicleInput))]
    public class RivalDriver : MonoBehaviour
    {
        const float WheelBase = 2.7f;
        const float CarWidth = 2.6f;           // lateral room two cars need
        const float EdgeMargin = 1.4f;
        const float StuckSeconds = 4f;

        [SerializeField] VehicleController car;
        [SerializeField] VehicleInput input;

        [Header("Pace per difficulty (Easy, Normal, Hard)")]
        [SerializeField] float[] cornerAccel = { 6.5f, 8.5f, 10.5f };
        [SerializeField] float[] brakeDecel = { 5.5f, 7.5f, 10f };
        [SerializeField] float[] topSpeed = { 48f, 62f, 82f };
        [SerializeField] float[] maxThrottle = { 0.7f, 0.85f, 1f };

        RaceManager race;
        Racer me;
        RaceRouteData route;
        DriverStyle style;
        System.Random random;
        float[] limit;                          // speed (m/s) at each route point
        float lateralTarget, lateralNow;
        float mistakeIn, mistakeLeft, mistakeSide;
        int mistake;
        float progressMark, noProgress, reverseLeft, flipped;

        public VehicleController Car => car;
        /// <summary>Times this rival had to be put back on the road, for the tests.</summary>
        public int Resets { get; private set; }

        /// <summary>For a driver added at run time (the player's car after the flag, and in tests).</summary>
        public void Bind(VehicleController controller, VehicleInput vehicleInput)
        {
            car = controller;
            input = vehicleInput;
        }

        public void CountReset() => Resets++;

        public void Begin(RaceManager manager, Racer racer, RaceRouteData data, DriverStyle driverStyle, Difficulty difficulty, int seed)
        {
            race = manager;
            me = racer;
            route = data;
            style = driverStyle;
            random = new System.Random(seed);
            int d = (int)difficulty;
            Plan(cornerAccel[d] * style.corner, brakeDecel[d] * style.braking, topSpeed[d]);
            throttleCap = maxThrottle[d];
            mistakeIn = Range(6f, 14f);
            mistakeLeft = 0f;
            Resets = 0;
            noProgress = reverseLeft = flipped = 0f;
            progressMark = racer.progress;
            lateralNow = lateralTarget = racer.lateral;
        }

        float throttleCap;

        float Range(float a, float b) => a + (float)random.NextDouble() * (b - a);

        /// <summary>Cornering speed from the curvature of the racing line, then slowed early enough for each bend.</summary>
        void Plan(float lateral, float decel, float top)
        {
            int n = route.centre.Length;
            if (limit == null || limit.Length != n) limit = new float[n];
            float ds = route.spacing;
            for (int i = 0; i < n; i++)
            {
                float s = i * ds;
                Vector3 a = route.Point(s - 10f, route.LineAt(s - 10f)), b = route.Point(s, route.LineAt(s)),
                        c = route.Point(s + 10f, route.LineAt(s + 10f));
                Vector2 u = new Vector2(b.x - a.x, b.z - a.z), v = new Vector2(c.x - b.x, c.z - b.z);
                float length = 0.5f * (u.magnitude + v.magnitude);
                float curvature = length > 1f ? Vector2.Angle(u, v) * Mathf.Deg2Rad / length : 0f;
                limit[i] = Mathf.Min(top, Mathf.Sqrt(lateral / Mathf.Max(curvature, 1e-4f)));
            }
            for (int pass = 0; pass < 2; pass++)
                for (int i = n - 1; i >= 0; i--)
                {
                    float next = limit[route.Index(i + 1)];
                    limit[i] = Mathf.Min(limit[i], Mathf.Sqrt(next * next + 2f * decel * ds));
                }
        }

        void FixedUpdate()
        {
            if (race == null || !race.Active || (!me.active && !me.eliminated)) return;
            float dt = Time.fixedDeltaTime;
            float speed = car.ForwardSpeed;
            if (race.State == RaceState.Countdown) { input.SetOverride(0f, 0f, 0f, true); return; }
            if (Recover(dt, speed)) return;

            Mistakes(dt);
            float s = me.s;
            float target = limit[route.Index(Mathf.FloorToInt(route.Wrap(s + Mathf.Max(0f, speed) * 0.3f) / route.spacing))];
            if (mistake == 1 && mistakeLeft > 0f) target *= 1.07f;            // brakes a little late

            float lookahead = Mathf.Clamp(4f + 0.34f * Mathf.Abs(speed), 7f, 32f);
            float room = route.HalfWidthAt(s + lookahead) - EdgeMargin;
            float wanted = route.LineAt(s + lookahead);
            if (mistake == 2 && mistakeLeft > 0f) wanted += mistakeSide * 1.8f;  // runs wide
            target = Traffic(s, speed, room, ref wanted, target);
            if (me.finished) target = FinishedSpeed(speed, ref wanted, room, target);
            else if (me.eliminated) target = 0f;
            lateralTarget = Mathf.Clamp(wanted, -room, room);
            lateralNow = Mathf.MoveTowards(lateralNow, lateralTarget, 5f * style.smoothness * dt);

            // Off the road: take it gently until back.
            if (Mathf.Abs(me.lateral) > route.HalfWidthAt(s) + 0.5f) target = Mathf.Min(target, 14f);

            float steer = SteerTo(route.Point(s + lookahead, lateralNow), lookahead);
            float over = speed - target;
            float brake = over > 0.6f && speed > 3f ? Mathf.Clamp01((over - 0.3f) * 0.3f) : 0f;
            float throttle = brake > 0f ? 0f : Mathf.Clamp01(-over * 0.4f + 0.15f) * throttleCap;
            if (speed > 8f) throttle *= 1f - 0.45f * Mathf.Abs(steer);
            if (mistake == 3 && mistakeLeft > 0f) throttle *= 0.6f;            // hesitates
            bool hold = target < 0.5f && speed < 2f;
            input.SetOverride(hold ? 0f : throttle, hold ? 0f : brake, steer, hold);
        }

        float SteerTo(Vector3 point, float lookahead)
        {
            Vector3 local = car.transform.InverseTransformPoint(point);
            float alpha = Mathf.Atan2(local.x, local.z);
            float wheelAngle = Mathf.Atan(2f * WheelBase * Mathf.Sin(alpha) / lookahead) * Mathf.Rad2Deg;
            VehicleConfig c = car.Config;
            float t = Mathf.Clamp01(car.Speed / (c.steerFullSpeedKmh / 3.6f));
            return Mathf.Clamp(wheelAngle / Mathf.Lerp(c.maxSteerAngle, c.minSteerAngle, Mathf.SmoothStep(0f, 1f, t)), -1f, 1f);
        }

        /// <summary>Moves round a slower car, keeps beside-each-other room, and never closes faster than it can stop.</summary>
        float Traffic(float s, float speed, float room, ref float wanted, float target)
        {
            var field = race.Racers;
            for (int i = 0; i < field.Count; i++)
            {
                Racer other = field[i];
                if (other == me || !other.active) continue;
                float ahead = route.Delta(s, other.s);
                if (ahead < -6f || ahead > 10f + speed * 1.4f) continue;

                if (ahead < 6f)
                {
                    // Alongside: stay on this side of them.
                    float side = me.lateral >= other.lateral ? 1f : -1f;
                    if ((wanted - other.lateral) * side < CarWidth) wanted = other.lateral + side * CarWidth;
                    continue;
                }
                float theirs = other.car.ForwardSpeed;
                if (theirs > speed + 2f && ahead > 12f) continue;
                if (Mathf.Abs(wanted - other.lateral) < CarWidth)
                {
                    // Pass on the side that has the room, the nearer one if both do.
                    bool right = other.lateral + CarWidth <= room, left = other.lateral - CarWidth >= -room;
                    if (right && (!left || me.lateral >= other.lateral)) wanted = other.lateral + CarWidth + 0.4f;
                    else if (left) wanted = other.lateral - CarWidth - 0.4f;
                }
                if (Mathf.Abs(me.lateral - other.lateral) < CarWidth - 0.3f)
                {
                    float gap = ahead - 5.5f - 2f * style.gap;
                    float safe = Mathf.Sqrt(Mathf.Max(0f, theirs * Mathf.Abs(theirs) + 2f * 6f * gap));
                    target = Mathf.Min(target, Mathf.Max(safe, theirs < 2f ? 4f : 0f));
                }
            }
            return target;
        }

        /// <summary>After the flag: slow down and park at the side, each a little further on.</summary>
        float FinishedSpeed(float speed, ref float wanted, float room, float target)
        {
            float past = me.progress - route.TotalDistance;
            float stop = 70f + 12f * me.finishOrder;
            wanted = room;
            float left = stop - past;
            return left <= 1f ? 0f : Mathf.Min(target, Mathf.Sqrt(2f * 4f * left), 30f);
        }

        void Mistakes(float dt)
        {
            if (mistakeLeft > 0f) { mistakeLeft -= dt; return; }
            mistake = 0;
            mistakeIn -= dt * style.mistakes;
            if (mistakeIn > 0f) return;
            mistake = 1 + random.Next(3);
            mistakeLeft = Range(0.6f, 1.4f);
            mistakeSide = random.Next(2) == 0 ? -1f : 1f;
            mistakeIn = Range(9f, 20f);
        }

        /// <summary>Backs out of a wall, or is put back on the road when stuck where the player cannot see it.</summary>
        bool Recover(float dt, float speed)
        {
            if (me.finished || me.eliminated) return false;
            flipped = Vector3.Dot(car.transform.up, Vector3.up) < 0.3f ? flipped + dt : 0f;
            if (Mathf.Abs(me.progress - progressMark) > 4f) { progressMark = me.progress; noProgress = 0f; }
            else noProgress += dt;

            bool lost = Mathf.Abs(me.lateral) > route.HalfWidthAt(me.s) + 25f;
            if (noProgress > StuckSeconds || flipped > 2f || lost)
            {
                if (!race.PlayerCanSee(car) || noProgress > 4f * StuckSeconds)
                {
                    race.PutOnRoute(me);
                    Resets++;
                    noProgress = reverseLeft = flipped = 0f;
                    progressMark = me.progress;
                    return true;
                }
            }

            if (reverseLeft > 0f)
            {
                reverseLeft -= dt;
                float steer = SteerTo(route.Point(me.s + 10f, route.LineAt(me.s + 10f)), 10f);
                input.SetOverride(0f, 0.7f, -steer, false);
                return true;
            }
            // Nearly stopped and not waiting behind another car: back up, then try again.
            if (noProgress > 1.8f && Mathf.Abs(speed) < 1f && !CarJustAhead()) reverseLeft = 1.4f;
            return false;
        }

        bool CarJustAhead()
        {
            var field = race.Racers;
            for (int i = 0; i < field.Count; i++)
            {
                Racer other = field[i];
                if (other == me || !other.active || other.car.Speed < 1f) continue;
                float ahead = route.Delta(me.s, other.s);
                if (ahead > 0f && ahead < 10f && Mathf.Abs(other.lateral - me.lateral) < CarWidth) return true;
            }
            return false;
        }
    }
}

using System.Collections.Generic;
using Redline.Vehicle;
using UnityEngine;

namespace Redline.Racing
{
    /// <summary>A bend of a drift route, in metres from the start line. side is +1 for a right turn.</summary>
    [System.Serializable]
    public struct DriftCorner
    {
        public float from, to, side, radius;
    }

    /// <summary>
    /// The numbers one drift driver is made of: six per corner (entry speed, start point, angle, line, throttle,
    /// handbrake time) followed by the general steering and throttle gains. REDLINE/Train Drift Rivals learns them.
    /// </summary>
    public static class DriftGenes
    {
        public const int PerCorner = 6, Gains = 9;
        public const int Entry = 0, Start = 1, Angle = 2, Line = 3, Throttle = 4, Handbrake = 5;
        public const int KAngle = 0, KRate = 1, KPath = 2, LookTime = 3, KSpeed = 4, KThrottleAngle = 5,
            ExitBefore = 6, Cruise = 7, ExitThrottle = 8;

        static readonly float[] CornerMin = { 9f, -6f, 17f, -0.3f, 0.3f, 0.06f };
        static readonly float[] CornerMax = { 32f, 32f, 48f, 0.9f, 1f, 0.7f };
        static readonly float[] CornerSpread = { 3f, 6f, 6f, 0.25f, 0.15f, 0.1f };
        static readonly float[] GainMin = { 0.005f, 0f, 0.005f, 0.25f, 0.01f, 0f, -6f, 18f, 0.2f };
        static readonly float[] GainMax = { 0.12f, 0.03f, 0.14f, 1.2f, 0.3f, 0.05f, 20f, 36f, 0.9f };
        static readonly float[] GainSpread = { 0.012f, 0.004f, 0.015f, 0.12f, 0.04f, 0.008f, 4f, 4f, 0.1f };
        static readonly float[] GainStart = { 0.035f, 0.006f, 0.04f, 0.6f, 0.08f, 0.012f, 4f, 26f, 0.5f };

        public static int Length(int corners) => corners * PerCorner + Gains;

        public static void Bounds(int index, int corners, out float min, out float max, out float spread)
        {
            int g = index - corners * PerCorner;
            if (g < 0)
            {
                int k = index % PerCorner;
                min = CornerMin[k]; max = CornerMax[k]; spread = CornerSpread[k];
            }
            else { min = GainMin[g]; max = GainMax[g]; spread = GainSpread[g]; }
        }

        /// <summary>The untrained driver: a sensible guess from each corner's radius.</summary>
        public static float[] Untrained(IReadOnlyList<DriftCorner> corners)
        {
            var genes = new float[Length(corners.Count)];
            for (int c = 0; c < corners.Count; c++)
            {
                int i = c * PerCorner;
                genes[i + Entry] = Mathf.Clamp(Mathf.Sqrt(9f * corners[c].radius), 12f, 24f);
                genes[i + Start] = 8f;
                genes[i + Angle] = 30f;
                genes[i + Line] = 0.4f;
                genes[i + Throttle] = 0.7f;
                genes[i + Handbrake] = 0.3f;
            }
            for (int g = 0; g < Gains; g++) genes[corners.Count * PerCorner + g] = GainStart[g];
            return genes;
        }
    }

    /// <summary>
    /// Drifts a car along a route through the same VehicleInput a player uses: brakes to the corner's entry speed,
    /// flicks with the handbrake, holds a slip angle with steering and throttle, links corners and straightens out.
    /// It only presses pedals: it never moves or turns the car itself.
    /// </summary>
    public class DriftDriver : MonoBehaviour
    {
        public enum Phase { Grip, Flick, Drift, Exit, Recover }

        const float WheelBase = 2.7f;
        const float EdgeMargin = 1.8f;
        const float Approach = 7f;                 // braking before a corner (m/s2)
        const float LinkGap = 30f;                 // corners closer than this are drifted as one
        const float CornerDegrees = 8f;            // of heading change over 16 m
        const float SideRoom = 3.8f;               // lateral room beside another car

        [SerializeField] VehicleController car;
        [SerializeField] VehicleInput input;

        RaceRouteData route;
        IReadOnlyList<DriftCorner> corners;
        float[] genes;
        float s, progress, offset, timer, slow, lastAngle, angleRate, reverseLeft, lost, search;
        int next, attempts;
        float stuckAt;

        public Phase State { get; private set; }
        public VehicleController Car => car;
        public float Progress => progress;
        public bool Driving { get; private set; }

        /// <summary>Difficulty: multipliers on entry speed, angle and throttle.</summary>
        public float SpeedScale = 1f, AngleScale = 1f, ThrottleScale = 1f;
        /// <summary>Tandem pace keeping: scales the speeds, and never drives faster than the cap.</summary>
        public float Pace = 1f, SpeedCap = 100f;
        /// <summary>After the finish: slow down and stop at the side.</summary>
        public bool Park;
        /// <summary>Other cars to leave room for, and the one to drive beside.</summary>
        public readonly List<VehicleController> Others = new List<VehicleController>();
        public VehicleController Partner;
        readonly List<float> otherS = new List<float>();

        public void Bind(VehicleController controller, VehicleInput vehicleInput)
        {
            car = controller;
            input = vehicleInput;
        }

        public void Begin(RaceRouteData data, IReadOnlyList<DriftCorner> bends, float[] driver, float atProgress)
        {
            route = data;
            corners = bends;
            genes = driver;
            progress = atProgress;
            s = route.Wrap(route.startS + atProgress);
            State = Phase.Grip;
            offset = timer = slow = lastAngle = angleRate = reverseLeft = lost = search = 0f;
            next = attempts = 0;
            stuckAt = -1000f;
            while (next < corners.Count - 1 && corners[next].to <= progress) next++;
            Driving = true;
            Park = false;
            Pace = 1f;
            SpeedCap = 100f;
            otherS.Clear();
        }

        public void Stop()
        {
            Driving = false;
            if (input != null) input.ClearOverride();
        }

        // ---------------------------------------------------------------- corners

        /// <summary>Heading change over 16 m at s, positive to the right.</summary>
        public static float Turn(RaceRouteData route, float s) =>
            Vector3.SignedAngle(route.Direction(s - 8f), route.Direction(s + 8f), Vector3.up);

        public static bool IsCornerAt(IReadOnlyList<DriftCorner> list, float progress)
        {
            for (int i = 0; i < list.Count; i++)
                if (progress >= list[i].from && progress <= list[i].to) return true;
            return false;
        }

        public static List<DriftCorner> FindCorners(RaceRouteData route)
        {
            var list = new List<DriftCorner>();
            float from = -1f, side = 0f, total = 0f;
            const float Step = 2f;
            for (float d = 0f; d <= route.lapLength; d += Step)
            {
                float turn = Turn(route, route.startS + d);
                float now = Mathf.Abs(turn) >= CornerDegrees ? Mathf.Sign(turn) : 0f;
                if (side != 0f && now != side)
                {
                    Add(list, from, d, side, total);
                    side = 0f;
                }
                if (now != 0f && side == 0f) { from = d; side = now; total = 0f; }
                if (side != 0f) total += Mathf.Abs(turn) * Step / 16f;
            }
            if (side != 0f) Add(list, from, route.lapLength, side, total);
            return list;
        }

        static void Add(List<DriftCorner> list, float from, float to, float side, float degrees)
        {
            if (to - from < 8f) return;
            if (list.Count > 0)
            {
                DriftCorner last = list[list.Count - 1];
                if (last.side == side && from - last.to <= 12f)
                {
                    last.to = to;
                    list[list.Count - 1] = last;
                    return;
                }
            }
            float radius = (to - from) / Mathf.Max(0.1f, degrees * Mathf.Deg2Rad);
            list.Add(new DriftCorner { from = from, to = to, side = side, radius = Mathf.Clamp(radius, 8f, 300f) });
        }

        // ---------------------------------------------------------------- driving

        float Gene(int corner, int k) => genes[corner * DriftGenes.PerCorner + k];
        float Gain(int k) => genes[corners.Count * DriftGenes.PerCorner + k];
        float EntrySpeed(int c) => Gene(c, DriftGenes.Entry) * SpeedScale;
        float FlickAt(int c) => corners[c].from - Gene(c, DriftGenes.Start);
        bool Linked(int c) => c + 1 < corners.Count && corners[c + 1].from - corners[c].to < LinkGap;

        void FixedUpdate()
        {
            if (!Driving || route == null) return;
            float dt = Time.fixedDeltaTime;
            Vector3 position = car.Body.position;
            float found = route.Nearest(position, s, 24f, out float lateral);
            if (Mathf.Abs(lateral) > route.HalfWidthAt(found) + 8f && (search -= dt) <= 0f)
            {
                search = 0.25f;
                float anywhere = route.NearestAnywhere(position, out float off);
                if (Mathf.Abs(off) <= route.HalfWidthAt(anywhere) && Mathf.Abs(route.Delta(s, anywhere)) < 80f)
                { found = anywhere; lateral = off; }
            }
            progress += route.Delta(s, found);
            s = found;
            offset = lateral;

            while (next < corners.Count - 1 && progress > corners[next].to && State == Phase.Grip) next++;

            float speed = car.ForwardSpeed;
            Vector3 along = route.Direction(s + 6f);
            float noseError = Vector3.SignedAngle(Vector3.ProjectOnPlane(car.transform.forward, Vector3.up), along, Vector3.up);
            if (Park) { Parking(speed, lateral); return; }
            if (Recover(dt, speed, noseError, lateral)) return;

            // The drift angle in the sense of the corner: positive is nose inside the line of travel.
            float side = corners.Count > 0 ? corners[next].side : 1f;
            float angle = -car.SlipAngle * side;
            angleRate = Mathf.Lerp(angleRate, (angle - lastAngle) / dt, 0.3f);
            lastAngle = angle;

            switch (State)
            {
                case Phase.Grip: Grip(speed, lateral, noseError); break;
                case Phase.Flick: Flick(dt); break;
                case Phase.Drift: Drifting(dt, speed, angle); break;
                case Phase.Exit: Exiting(angle); break;
            }
        }

        /// <summary>Racing line: wide before a corner, in toward the apex, plus room for other cars.</summary>
        float LineAt(float at)
        {
            float half = route.HalfWidthAt(route.startS + at);
            float room = Mathf.Max(0.5f, half - EdgeMargin);
            float wanted = 0f;
            for (int c = Mathf.Max(0, next - 1); c < corners.Count && c <= next + 1; c++)
            {
                DriftCorner k = corners[c];
                if (at >= k.from && at <= k.to)
                {
                    float t = Mathf.Sin(Mathf.PI * Mathf.InverseLerp(k.from, k.to, at));
                    wanted = k.side * room * Mathf.Lerp(-0.35f, Gene(c, DriftGenes.Line), t);
                    break;
                }
                if (at < k.from && at > k.from - 35f)
                {
                    wanted = -k.side * room * 0.35f * Mathf.InverseLerp(k.from - 35f, k.from, at);
                    break;
                }
            }
            return Mathf.Clamp(Space(wanted, room), -room, room);
        }

        /// <summary>Moves the wanted line away from cars alongside or just ahead, or beside the tandem partner.</summary>
        float Space(float wanted, float room)
        {
            while (otherS.Count < Others.Count) otherS.Add(s);
            for (int i = 0; i < Others.Count; i++)
            {
                VehicleController other = Others[i];
                if (other == null || !other.gameObject.activeInHierarchy) continue;
                Vector3 p = other.Body.position;
                if ((p - car.Body.position).sqrMagnitude > 30f * 30f) { otherS[i] = s; continue; }
                otherS[i] = route.Nearest(p, otherS[i], 36f, out float theirs);
                float ahead = route.Delta(s, otherS[i]);
                bool partner = other == Partner;
                if (ahead < -7f || ahead > (partner ? 14f : 18f)) continue;
                float away = offset >= theirs ? 1f : -1f;
                // No room on this side: take the other one.
                if (Mathf.Abs(theirs + away * SideRoom) > room + 1f) away = -away;
                // Beside the partner, but never out at the edge where a slide would meet the wall.
                if (partner) wanted = Mathf.Clamp(theirs + away * SideRoom, -room * 0.6f, room * 0.6f);
                else if ((wanted - theirs) * away < SideRoom) wanted = theirs + away * SideRoom;
            }
            return wanted;
        }

        /// <summary>A car close ahead in the same line: how fast this one may go.</summary>
        float TrafficCap()
        {
            float cap = SpeedCap;
            Vector3 forward = car.Body.linearVelocity.sqrMagnitude > 4f
                ? car.Body.linearVelocity.normalized : car.transform.forward;
            for (int i = 0; i < Others.Count; i++)
            {
                VehicleController other = Others[i];
                if (other == null || !other.gameObject.activeInHierarchy) continue;
                Vector3 to = other.Body.position - car.Body.position;
                float ahead = Vector3.Dot(to, forward);
                if (ahead <= 0f || ahead > 30f) continue;
                float across = (to - forward * ahead).magnitude;
                if (across > 2.8f) continue;
                float theirs = Vector3.Dot(other.Body.linearVelocity, forward);
                cap = Mathf.Min(cap, Mathf.Max(4f, theirs + (ahead - 9f) * 0.5f));
            }
            return cap;
        }

        float SteerToward(Vector3 point, float lookahead)
        {
            Vector3 local = car.transform.InverseTransformPoint(point);
            float alpha = Mathf.Atan2(local.x, local.z);
            float wheelAngle = Mathf.Atan(2f * WheelBase * Mathf.Sin(alpha) / lookahead) * Mathf.Rad2Deg;
            VehicleConfig c = car.Config;
            float t = Mathf.Clamp01(car.Speed / (c.steerFullSpeedKmh / 3.6f));
            return Mathf.Clamp(wheelAngle / Mathf.Lerp(c.maxSteerAngle, c.minSteerAngle, Mathf.SmoothStep(0f, 1f, t)), -1f, 1f);
        }

        void Grip(float speed, float lateral, float noseError)
        {
            float target = Mathf.Min(Gain(DriftGenes.Cruise) * Pace, TrafficCap());
            for (int c = next; c < corners.Count && c <= next + 2; c++)
            {
                if (progress > corners[c].to) continue;
                float entry = EntrySpeed(c), far = Mathf.Max(0f, FlickAt(c) - progress);
                target = Mathf.Min(target, Mathf.Sqrt(entry * entry + 2f * Approach * far));
            }
            if (Mathf.Abs(lateral) > route.HalfWidthAt(s) + 0.5f) target = Mathf.Min(target, 14f);

            if (corners.Count > 0 && progress >= FlickAt(next) && progress < corners[next].to - 6f && speed > 9f
                && speed < EntrySpeed(next) + 4f && TrafficCap() > 9f && Mathf.Abs(noseError) < 70f && Mathf.Abs(lateral) < route.HalfWidthAt(s))
            {
                StartFlick(next);
                Flick(0f);
                return;
            }

            float lookahead = Mathf.Clamp(4f + 0.34f * Mathf.Abs(speed), 7f, 30f);
            float steer = SteerToward(route.Point(route.startS + progress + lookahead, LineAt(progress + lookahead)), lookahead);
            float over = speed - target;
            // Braking hard with the wheel turned unsettles the rear, so ease off the pedal while steering.
            float brake = over > 0.8f && speed > 3f ? Mathf.Clamp01((over - 0.4f) * 0.3f) * (1f - 0.6f * Mathf.Abs(steer)) : 0f;
            float throttle = brake > 0f ? 0f : Mathf.Clamp01(-over * 0.4f + 0.15f);
            // A slide left over from the last corner: steer into it and go gently until it is gone.
            float slide = car.SlipAngle;
            if (Mathf.Abs(slide) > 10f && speed > 4f)
            {
                steer = Mathf.Clamp(0.4f * steer + slide * 0.04f, -1f, 1f);
                brake *= 0.3f;
                throttle = Mathf.Min(throttle, 0.3f);
            }
            input.SetOverride(throttle, brake, steer, false);
        }

        void StartFlick(int c)
        {
            next = c;
            State = Phase.Flick;
            timer = Gene(c, DriftGenes.Handbrake);
            slow = 0f;
        }

        void Flick(float dt)
        {
            input.SetOverride(1f, 0f, corners[next].side, true);
            timer -= dt;
            if (timer <= 0f) { State = Phase.Drift; slow = 0f; lastAngle = -car.SlipAngle * corners[next].side; angleRate = 0f; }
        }

        void Drifting(float dt, float speed, float angle)
        {
            DriftCorner corner = corners[next];
            if (progress > corner.to - Gain(DriftGenes.ExitBefore))
            {
                if (Linked(next))
                {
                    DriftCorner following = corners[next + 1];
                    if (following.side == corner.side) { next++; return; }
                    // The other way: hold this drift until the next flick point, then swing the car across.
                    if (progress >= FlickAt(next + 1) || progress >= following.from) { StartFlick(next + 1); return; }
                }
                else { State = Phase.Exit; timer = 0f; return; }
            }

            float wanted = Gene(next, DriftGenes.Angle) * AngleScale;
            float look = Mathf.Clamp(Gain(DriftGenes.LookTime) * speed, 7f, 28f);
            Vector3 point = route.Point(route.startS + progress + look, LineAt(progress + look));
            Vector3 velocity = Vector3.ProjectOnPlane(car.Body.linearVelocity, Vector3.up);
            float error = Vector3.SignedAngle(velocity, Vector3.ProjectOnPlane(point - car.Body.position, Vector3.up), Vector3.up)
                          * corner.side;       // positive: the car has to turn tighter
            float u = Gain(DriftGenes.KAngle) * (wanted - angle) - Gain(DriftGenes.KRate) * angleRate
                      + Gain(DriftGenes.KPath) * error;
            float throttle = Gene(next, DriftGenes.Throttle) * ThrottleScale
                             + Gain(DriftGenes.KSpeed) * (EntrySpeed(next) - speed)
                             + Gain(DriftGenes.KThrottleAngle) * (wanted - angle);
            if (angle > 60f) { u = -1f; throttle = 0.35f; }                       // catch it before it spins
            if (speed > TrafficCap() + 1f) throttle = 0.25f;
            input.SetOverride(Mathf.Clamp(throttle, 0.25f, 1f), 0f, corner.side * Mathf.Clamp(u, -1f, 1f), false);

            // Lost the drift with a good part of the corner still to come: flick it again.
            slow = angle < 9f ? slow + dt : 0f;
            if (slow > 0.45f && progress < corner.to - 14f && speed > 9f) StartFlick(next);
        }

        void Exiting(float angle)
        {
            float lookahead = Mathf.Clamp(5f + 0.35f * Mathf.Abs(car.ForwardSpeed), 8f, 30f);
            Vector3 point = route.Point(route.startS + progress + lookahead, LineAt(progress + lookahead));
            float steer = SteerToward(point, lookahead);
            // Counter-steer against what is left of the slide; it gives the rear its grip back.
            if (angle > 10f) steer = Mathf.Clamp(steer - corners[next].side * angle * Gain(DriftGenes.KAngle), -1f, 1f);
            input.SetOverride(Gain(DriftGenes.ExitThrottle) * ThrottleScale, 0f, steer, false);
            if ((Mathf.Abs(angle) < 9f && Mathf.Abs(angleRate) < 30f) || progress > corners[next].to + 40f)
            {
                State = Phase.Grip;
                if (progress > corners[next].to - Gain(DriftGenes.ExitBefore) && next < corners.Count - 1) next++;
            }
        }

        /// <summary>
        /// After a spin or a crash: turns the car round on the throttle and handbrake, or backs away from what it
        /// is stuck against, then carries on.
        /// </summary>
        bool Recover(float dt, float speed, float noseError, float lateral)
        {
            bool wrongWay = Mathf.Abs(noseError) > 100f;
            if (State != Phase.Recover)
            {
                slow = State == Phase.Flick || State == Phase.Drift ? slow : 0f;
                lost = Mathf.Abs(speed) < 1.5f ? lost + dt : 0f;
                // Waits a little behind another car, but never for ever: two stopped cars must not hold each other.
                if (!(wrongWay && car.Speed < 14f) && lost < (CarAhead() ? 3f : 1.2f)) return false;
                State = Phase.Recover;
                attempts = Mathf.Abs(progress - stuckAt) < 6f ? attempts + 1 : 0;
                stuckAt = progress;
                reverseLeft = wrongWay ? 0f : 1.8f + 0.6f * Mathf.Min(attempts, 2);
                timer = 0f;
            }

            timer += dt;
            float lookahead = 10f;
            float toRoad = SteerToward(route.Point(route.startS + progress + lookahead, 0f), lookahead);
            if (reverseLeft > 0f)
            {
                reverseLeft -= dt;
                // S drives backwards once the car is slow enough.
                input.SetOverride(0f, 0.8f, attempts % 2 == 0 ? -toRoad : toRoad, false);
                if (reverseLeft <= 0f) timer = 0f;
            }
            else if (speed < -2f) input.SetOverride(1f, 0f, 0f, false);      // rolling back: W is the brake
            else if (Mathf.Abs(noseError) > 30f)
            {
                if (car.SpeedKmh > 22f) input.SetOverride(0f, 1f, 0f, false);
                else input.SetOverride(1f, 0f, Mathf.Sign(noseError), true);
                if (timer > 4f || (timer > 1.5f && car.Speed < 0.7f)) reverseLeft = 1.8f;
            }
            else
            {
                State = Phase.Grip;
                lost = slow = 0f;
                while (next < corners.Count - 1 && corners[next].to <= progress + 8f) next++;
            }
            return true;
        }

        bool CarAhead()
        {
            for (int i = 0; i < Others.Count; i++)
            {
                VehicleController other = Others[i];
                if (other == null || !other.gameObject.activeInHierarchy) continue;
                Vector3 to = other.Body.position - car.Body.position;
                if (to.sqrMagnitude < 100f && Vector3.Dot(to, car.transform.forward) > 0f) return true;
            }
            return false;
        }

        void Parking(float speed, float lateral)
        {
            float lookahead = Mathf.Clamp(4f + 0.34f * Mathf.Abs(speed), 7f, 30f);
            float room = route.HalfWidthAt(s) - EdgeMargin;
            float steer = SteerToward(route.Point(route.startS + progress + lookahead, Mathf.Clamp(Space(lateral >= 0f ? room : -room, room), -room, room)), lookahead);
            float target = Mathf.Min(14f, TrafficCap());
            bool stop = progress > route.lapLength + 45f || progress > route.Length - route.startS - 15f && !route.closed;
            if (stop) target = 0f;
            float over = speed - target;
            bool hold = stop && speed < 2f;
            input.SetOverride(hold || over > 0f ? 0f : 0.4f, hold || over <= 0.5f ? 0f : Mathf.Clamp01(over * 0.2f), steer, hold);
        }
    }
}

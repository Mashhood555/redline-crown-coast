using Redline.Racing;
using Redline.Vehicle;
using UnityEngine;

namespace Redline.Police
{
    public enum PoliceMode { Parked, Patrol, Chase, Race }

    /// <summary>
    /// Drives a police car through the same VehicleInput a player uses. Patrols keep to the right and take it
    /// easy; a chase follows the road graph to the target and goes straight for it when close and in sight.
    /// </summary>
    public class PoliceDriver : MonoBehaviour
    {
        const float WheelBase = 2.7f;
        const float DirectRange = 55f;
        const float PatrolSpeed = 14f;
        const float CornerAccel = 8.5f, PlanDecel = 7f;
        const float MaxClosing = 5f;            // m/s faster than the target when about to touch it

        [SerializeField] VehicleController car;
        [SerializeField] VehicleInput input;

        readonly int[] path = new int[512];
        PoliceManager police;
        RoadGraph graph;
        int length, at;
        float replanIn, reverseLeft, stuck, sightIn;
        bool sight;

        public PoliceMode Mode { get; private set; }
        public VehicleController Target { get; set; }
        /// <summary>Which side of the target this car takes: 0 behind, 1 left, 2 right, 3 ahead.</summary>
        public int Role { get; set; }
        /// <summary>Seconds without getting anywhere, for the manager to move the car.</summary>
        public float Stuck => stuck;
        public float TopSpeed { get; set; } = 60f;

        // In a race the car follows the route instead of the road graph.
        public RaceRouteData Route { get; private set; }
        public float S { get; set; }
        public float Lateral { get; private set; }

        public void Init(PoliceManager manager, RoadGraph roads)
        {
            police = manager;
            graph = roads;
        }

        public void SetMode(PoliceMode mode, VehicleController target = null)
        {
            Mode = mode;
            Target = target;
            length = at = 0;
            replanIn = reverseLeft = stuck = sightIn = 0f;
            sight = false;
            car.PowerScale = 1f;
        }

        public void Race(RaceRouteData route, float s)
        {
            SetMode(PoliceMode.Race);
            Route = route;
            S = s;
        }

        void FixedUpdate()
        {
            if (police == null) return;
            float dt = Time.fixedDeltaTime;
            float speed = car.ForwardSpeed;
            if (Mode == PoliceMode.Parked) { input.SetOverride(0f, 0f, 0f, true); return; }

            if (reverseLeft > 0f)
            {
                reverseLeft -= dt;
                input.SetOverride(0f, 0.7f, reverseSteer, false);
                return;
            }

            Vector3 aim;
            float wanted;
            float lookahead = Mathf.Clamp(5f + 0.34f * Mathf.Abs(speed), 7f, 32f);
            if (Mode == PoliceMode.Race) wanted = AimRace(lookahead, speed, out aim);
            else if (Mode == PoliceMode.Chase && Target != null && Direct(dt)) wanted = AimDirect(out aim);
            else wanted = AimPath(dt, lookahead, out aim);

            wanted = Mathf.Min(wanted, TopSpeed);
            wanted = police.Avoid(this, car, wanted, ref aim);

            Vector3 local = car.transform.InverseTransformPoint(aim);
            float steer = SteerTo(local);
            if (local.z < 0f) wanted = Mathf.Min(wanted, 7f);       // turning round

            float over = speed - wanted;
            float brake = over > 0.6f && speed > 3f ? Mathf.Clamp01((over - 0.3f) * 0.3f) : 0f;
            float throttle = brake > 0f ? 0f : Mathf.Clamp01(-over * 0.4f + 0.15f);
            if (speed > 8f) throttle *= 1f - 0.45f * Mathf.Abs(steer);
            bool hold = wanted < 0.5f && Mathf.Abs(speed) < 2f;
            input.SetOverride(hold ? 0f : throttle, hold ? 0f : brake, steer, hold);

            // Wants to move but cannot: back out, the other way round.
            bool blocked = !hold && wanted > 3f && Mathf.Abs(speed) < 1f;
            stuck = blocked ? stuck + dt : Mathf.Abs(speed) > 3f || hold ? 0f : stuck;
            if (blocked && stuck % 3f > 1.6f)
            {
                reverseLeft = 1.3f;
                reverseSteer = -steer;
                stuck += 1.4f;
            }
        }

        float reverseSteer;

        float SteerTo(Vector3 local)
        {
            float alpha = Mathf.Atan2(local.x, local.z);
            float distance = Mathf.Max(5f, new Vector2(local.x, local.z).magnitude);
            float wheelAngle = Mathf.Atan(2f * WheelBase * Mathf.Sin(alpha) / distance) * Mathf.Rad2Deg;
            if (local.z < 0f) wheelAngle = Mathf.Sign(local.x) * 90f;
            VehicleConfig c = car.Config;
            float t = Mathf.Clamp01(car.Speed / (c.steerFullSpeedKmh / 3.6f));
            return Mathf.Clamp(wheelAngle / Mathf.Lerp(c.maxSteerAngle, c.minSteerAngle, Mathf.SmoothStep(0f, 1f, t)), -1f, 1f);
        }

        bool Direct(float dt)
        {
            Vector3 to = Target.Body.position - car.Body.position;
            if (to.sqrMagnitude > DirectRange * DirectRange || Mathf.Abs(to.y) > 6f) return false;
            if ((sightIn -= dt) <= 0f)
            {
                sightIn = 0.2f;
                sight = police.LineOfSight(car.Body.position, Target);
            }
            return sight;
        }

        /// <summary>Straight for the target: beside it or in front of it by role, never much faster when close.</summary>
        float AimDirect(out Vector3 aim)
        {
            Rigidbody body = Target.Body;
            Vector3 gap = body.position - car.Body.position;
            float distance = gap.magnitude;
            Vector3 heading = Target.transform.forward;
            Vector3 side = Target.transform.right;
            float theirs = Target.Speed;
            float ahead = Vector3.Dot(-gap, heading);           // how far this car is in front of the target

            Vector3 offset = Role == 1 ? -side * 3f : Role == 2 ? side * 3f : Role == 3 ? heading * 9f : Vector3.zero;
            // Behind it, come alongside before going past.
            if (Role == 3 && ahead < 2f) offset = side * 3.2f + heading * 9f;
            float lead = Mathf.Clamp01(distance / 40f);
            aim = body.position + body.linearVelocity * lead + offset * Mathf.Clamp01((distance - 3f) / 8f);

            float wanted = theirs + Mathf.Clamp((distance - 7f) * 0.6f, -2f, 16f);
            if (Role == 3 && ahead > 4f) wanted = Mathf.Max(0f, theirs - 3f);       // blocks
            if (distance < 14f) wanted = Mathf.Min(wanted, theirs + MaxClosing);
            // A stopped car is closed in on gently and held there.
            if (theirs < 4f && distance < 7f) wanted = 0f;
            else if (theirs < 4f) wanted = Mathf.Max(wanted, Mathf.Min(10f, (distance - 6f) * 0.8f));
            car.PowerScale = 1f;
            return wanted;
        }

        /// <summary>Along the road graph, slowed early enough for the bends and junctions ahead.</summary>
        float AimPath(float dt, float lookahead, out Vector3 aim)
        {
            bool chase = Mode == PoliceMode.Chase && Target != null;
            if ((replanIn -= dt) <= 0f || at >= length - 1) Replan(chase);
            Vector3 position = car.Body.position;
            if (length == 0)
            {
                aim = chase ? Target.Body.position : position + car.transform.forward * 10f;
                return chase ? 10f : 0f;
            }
            while (at < length - 1 && Passed(position, at)) at++;

            // The aim point: lookahead metres further along the path.
            Vector3 from = position;
            float left = lookahead;
            aim = Way(at, chase);
            for (int i = at; i < length; i++)
            {
                Vector3 next = Way(i, chase);
                float d = Vector3.Distance(from, next);
                aim = d >= left ? Vector3.Lerp(from, next, left / d) : next;
                if (d >= left) break;
                left -= d;
                from = next;
            }

            float wanted = chase ? TopSpeed : PatrolSpeed;
            float along = Vector3.Distance(position, Way(at, chase));
            for (int i = Mathf.Max(1, at); i < length - 1 && along < 160f; i++)
            {
                Vector3 u = Way(i, chase) - Way(i - 1, chase), v = Way(i + 1, chase) - Way(i, chase);
                u.y = v.y = 0f;
                float turn = Vector3.Angle(u, v) * Mathf.Deg2Rad;
                if (turn > 0.03f)
                {
                    float corner = CornerAccel * Mathf.Max(6f, 0.5f * (u.magnitude + v.magnitude)) / turn;
                    wanted = Mathf.Min(wanted, Mathf.Sqrt(corner + 2f * PlanDecel * Mathf.Max(0f, along - 6f)));
                }
                along += v.magnitude;
            }
            car.PowerScale = chase && (Target.Body.position - position).sqrMagnitude > 90f * 90f ? 1.12f : 1f;
            return wanted;
        }

        Vector3 Way(int i, bool chase)
        {
            Vector3 p = graph.pos[path[i]];
            if (chase) return p;
            // Patrols drive on the right.
            Vector3 along = graph.pos[path[Mathf.Min(length - 1, i + 1)]] - graph.pos[path[Mathf.Max(0, i - 1)]];
            along.y = 0f;
            return p + new Vector3(along.z, 0f, -along.x).normalized * graph.half[path[i]] * 0.45f;
        }

        bool Passed(Vector3 position, int i)
        {
            Vector3 a = graph.pos[path[i]], b = graph.pos[path[i + 1]];
            Vector3 segment = b - a, off = position - a;
            segment.y = off.y = 0f;
            return off.sqrMagnitude < 25f || Vector3.Dot(off, segment) > 0f && off.sqrMagnitude < segment.sqrMagnitude * 4f;
        }

        void Replan(bool chase)
        {
            replanIn = chase ? 0.7f : 30f;
            Vector3 position = car.Body.position;
            Vector3 forward = car.transform.forward;
            int start = graph.Nearest(position);
            // Start from the node ahead, so a new plan does not send the car back.
            Vector3 to = graph.pos[start] - position;
            if (Vector3.Dot(to, forward) < 0f) start = graph.Walk(start, forward, 8f, out _);
            int goal;
            if (chase) goal = graph.Nearest(Target.Body.position);
            else if (length > 0 && at < length - 1) goal = path[length - 1];
            else
            {
                goal = graph.Walk(start, forward, 140f, out Vector3 heading);
                if (goal == start || Random.value < 0.3f) goal = Random.Range(0, graph.Count);
            }
            length = graph.Path(start, goal, path);
            at = 0;
        }

        /// <summary>In a race: overtake the target, then get in its way, along the route.</summary>
        float AimRace(float lookahead, float speed, out Vector3 aim)
        {
            S = Route.Nearest(car.Body.position, S, 40f, out float lateral);
            Lateral = lateral;
            float room = Route.HalfWidthAt(S + lookahead) - 1.4f;
            float line = Route.LineAt(S + lookahead);
            float wanted = police.RaceOver ? 0f : 30f;
            Racer quarry = police.Quarry(this);
            Racer let = police.LettingGo(this);
            if (let != null && !police.RaceOver)
            {
                // To the edge away from that car, at a speed that pulls the two apart.
                line = let.lateral > 0f ? -room : room;
                float theirs = let.car.ForwardSpeed;
                // Behind a moving car: drop back. Otherwise, or behind a slow one: get away ahead of it.
                wanted = theirs > 14f && Route.Delta(S, let.s) > 0f ? theirs - 12f : theirs + 12f;
                car.PowerScale = 1f;
            }
            else if (quarry != null)
            {
                float behind = Route.Delta(S, quarry.s);        // positive: the quarry is ahead
                float theirs = quarry.car.ForwardSpeed;
                if (behind > 25f) wanted = theirs + 18f;
                else if (behind > -3f)
                {
                    line = quarry.lateral + (quarry.lateral > 0f ? -3.2f : 3.2f);
                    wanted = theirs + 6f;
                }
                else
                {
                    line = quarry.lateral;                      // blocks
                    wanted = Mathf.Max(20f, theirs - (behind > -18f ? 2.5f : 8f));
                }
                car.PowerScale = behind > 40f ? 1.2f : 1f;
            }
            // Bends ahead.
            for (float d = 0f; d < 130f; d += 10f)
            {
                float turn = Vector3.Angle(Route.Direction(S + d), Route.Direction(S + d + 12f)) * Mathf.Deg2Rad;
                if (turn > 0.03f)
                    wanted = Mathf.Min(wanted, Mathf.Sqrt(CornerAccel * 12f / turn + 2f * PlanDecel * d));
            }
            aim = Route.Point(S + lookahead, Mathf.Clamp(line, -room, room));
            return wanted;
        }
    }
}

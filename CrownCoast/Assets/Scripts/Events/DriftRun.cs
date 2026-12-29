using System.Collections.Generic;
using Redline.Racing;
using Redline.Vehicle;
using UnityEngine;

namespace Redline.Events
{
    /// <summary>
    /// One car's run along a drift route: progress, live score and the measures of how it drifted. The events,
    /// the training and the tests all use this, so their numbers mean the same thing.
    /// </summary>
    public class DriftRun
    {
        public const float JumpAhead = 60f;           // furthest a car off the route may rejoin ahead of where it left
        public const float MinSlip = 15f, MaxSlip = 50f;

        public readonly DriftScorer scorer = new DriftScorer();
        public VehicleController car;
        public CarContacts contacts;
        RaceRouteData route;
        IReadOnlyList<DriftCorner> corners;
        RoadMap map;
        Vector3 previous;
        float sinceCheck, combo;
        int seenHard, firstWall;
        bool spinning;

        public float S { get; private set; }
        /// <summary>Metres from the start line.</summary>
        public float Progress { get; private set; }
        public float Time { get; private set; }
        public bool Missed { get; private set; }
        public bool OffRoad { get; private set; }
        public bool Finished { get; private set; }
        public float CornerDistance { get; private set; }
        public float DriftDistance { get; private set; }
        /// <summary>Longest scored drift without a break, in seconds.</summary>
        public float LongestDrift { get; private set; }
        public int WallHits => contacts.WallHits - firstWall;
        public int Spins { get; private set; }
        public float Share => CornerDistance > 0f ? DriftDistance / CornerDistance : 0f;
        public float Total => Mathf.Round(scorer.Banked + scorer.Current);

        /// <summary>This car is in a scoring drift now.</summary>
        public bool Drifting => !OffRoad && car.DriftAngle > DriftScorer.MinAngle && car.SpeedKmh > DriftScorer.MinSpeedKmh;

        /// <summary>map may be null: then off road means off the route's asphalt.</summary>
        public void Start(VehicleController vehicle, RaceRouteData data, IReadOnlyList<DriftCorner> bends, RoadMap roads)
        {
            car = vehicle;
            route = data;
            corners = bends;
            map = roads;
            if (contacts == null || contacts.gameObject != car.gameObject)
                if (!car.TryGetComponent(out contacts)) contacts = car.gameObject.AddComponent<CarContacts>();
            previous = car.Body.position;
            S = route.NearestAnywhere(previous, out _);
            Progress = route.Delta(route.startS, S);
            scorer.Reset();
            Time = CornerDistance = DriftDistance = LongestDrift = combo = 0f;
            sinceCheck = 1f;
            seenHard = contacts.HardHits;
            firstWall = contacts.WallHits;
            Missed = OffRoad = Finished = spinning = false;
            Spins = 0;
        }

        /// <summary>The car has been put somewhere (training only, or a stuck rival put back on the road).</summary>
        public void Jump(float progress)
        {
            previous = car.Body.position;
            S = route.Wrap(route.startS + progress);
            Progress = progress;
            seenHard = contacts.HardHits;
            scorer.Lose();
        }

        public void Step(float dt, float bonus = 1f)
        {
            if (Finished) return;
            Time += dt;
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
                float outside = map != null ? map.OffRoad(position)
                    : OffRoute(position) - route.HalfWidthAt(S);
                OffRoad = outside > 0f;
                if (outside > DriftRules.Shoulder) scorer.Lose();
            }
            // Only a hard crash ends the combo; a light touch does not.
            DriftRules.Step(scorer, car, dt, contacts.HardHits != seenHard, OffRoad, bonus);
            seenHard = contacts.HardHits;

            combo = scorer.Current > 0f ? combo + dt : 0f;
            LongestDrift = Mathf.Max(LongestDrift, combo);

            float angle = car.DriftAngle, speed = car.Speed;
            if (DriftDriver.IsCornerAt(corners, Progress))
            {
                CornerDistance += speed * dt;
                if (angle >= MinSlip && angle <= MaxSlip && speed * 3.6f > DriftScorer.MinSpeedKmh) DriftDistance += speed * dt;
            }
            if (!spinning && speed > 3f && Vector3.Dot(car.transform.forward, car.Body.linearVelocity) < -0.2f * speed)
            { spinning = true; Spins++; }
            else if (spinning && angle < 30f && car.ForwardSpeed > 3f) spinning = false;

            if (Progress >= route.lapLength)
            {
                Finished = true;
                scorer.Bank();
            }
        }

        float OffRoute(Vector3 position)
        {
            route.Nearest(position, S, 12f, out float lateral);
            return Mathf.Abs(lateral);
        }

        /// <summary>How far along the route the car is; cutting across it does not count.</summary>
        void Track(Vector3 position, bool jumped)
        {
            float s = route.Nearest(position, S, jumped ? 60f : 16f, out float lateral);
            if (Mathf.Abs(lateral) <= route.HalfWidthAt(s) + 6f)
            {
                Progress += route.Delta(S, s);
                S = s;
                Missed = false;
                return;
            }
            float found = route.NearestAnywhere(position, out float off);
            if (Mathf.Abs(off) > route.HalfWidthAt(found)) return;
            float ahead = route.Delta(S, found);
            if (ahead <= JumpAhead) { Progress += ahead; S = found; }
            else Missed = true;
        }
    }
}

using UnityEngine;

namespace Redline.Events
{
    /// <summary>What ends or pauses a drift on the road, shared by the drift zones and the drift events.</summary>
    public static class DriftRules
    {
        public const float Shoulder = 1.5f;            // metres of shoulder before the drift is lost

        public static void Step(DriftScorer scorer, Vehicle.VehicleController car, float dt, bool hit, bool offRoad,
                                float bonus = 1f)
        {
            int grass = 0, ground = 0;
            for (int i = 0; i < 4; i++)
            {
                if (car.WheelGrounded(i)) ground++;
                if (car.WheelGrass(i) > 0.5f) grass++;
            }
            if (hit || grass >= 2) scorer.Lose();
            scorer.Tick(dt, car.DriftAngle, car.SpeedKmh, ground >= 2 && grass == 0 && !offRoad, bonus);
        }
    }

    /// <summary>Drift points: no scene access, so the rules can be tested on their own.</summary>
    public class DriftScorer
    {
        public const float MinSpeedKmh = 30f, MinAngle = 12f, MaxAngle = 60f;
        public const float Grace = 1f;                 // seconds a drift survives a change of direction
        public const float MaxMultiplier = 4f;
        const float SecondsPerStep = 1.5f;             // of drifting, for each +1 of the multiplier

        public float Banked { get; private set; }
        public float Current { get; private set; }
        public float Multiplier { get; private set; } = 1f;
        public float BestMultiplier { get; private set; } = 1f;

        float chain, grace;

        public void Reset()
        {
            Banked = 0f;
            BestMultiplier = 1f;
            End();
        }

        /// <summary>One physics step. onAsphalt means the car is on the ground and on the road.</summary>
        public void Tick(float dt, float angle, float speedKmh, bool onAsphalt, float bonus = 1f)
        {
            if (onAsphalt && speedKmh > MinSpeedKmh && angle > MinAngle && angle < 120f)
            {
                chain += dt;
                grace = Grace;
                Multiplier = Mathf.Min(MaxMultiplier, 1f + chain / SecondsPerStep);
                BestMultiplier = Mathf.Max(BestMultiplier, Multiplier);
                Current += Mathf.Min(angle, MaxAngle) * speedKmh * 0.1f * Multiplier * bonus * dt;
            }
            else if (Current > 0f)
            {
                grace -= dt;
                if (grace <= 0f) Bank();
            }
        }

        public void Bank()
        {
            Banked += Current;
            End();
        }

        /// <summary>A hit or leaving the road: the unbanked drift is gone.</summary>
        public void Lose() => End();

        void End()
        {
            Current = chain = grace = 0f;
            Multiplier = 1f;
        }
    }
}

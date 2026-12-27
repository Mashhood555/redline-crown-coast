using UnityEngine;

namespace Redline.Events
{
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
        public void Tick(float dt, float angle, float speedKmh, bool onAsphalt)
        {
            if (onAsphalt && speedKmh > MinSpeedKmh && angle > MinAngle && angle < 120f)
            {
                chain += dt;
                grace = Grace;
                Multiplier = Mathf.Min(MaxMultiplier, 1f + chain / SecondsPerStep);
                BestMultiplier = Mathf.Max(BestMultiplier, Multiplier);
                Current += Mathf.Min(angle, MaxAngle) * speedKmh * 0.1f * Multiplier * dt;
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

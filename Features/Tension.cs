using System;

namespace MonkeRip
{
    // Two hands on one player: one holds the torso, the other pulls. Strain is how far the hands spread since the second grip;
    // it tears the moment that reaches TearSpread, with no hold time. The smoothed value is only for the drawn stretch and rumble.
    // No game calls.
    public sealed class Tension
    {
        public float Value { get; private set; }      // 0..1, smoothed
        public float Peak { get; private set; }
        public float SpreadPeak { get; private set; }

        // Spread already divided by avatar scale. True when it tears.
        public bool Step(float spread, float dt)
        {
            SpreadPeak = Math.Max(SpreadPeak, spread);
            float target = Math.Min(1f, Math.Max(0f, spread / Settings.TearSpread));
            Value += (target - Value) * (1f - (float)Math.Exp(-Settings.StrainRise * dt));
            Peak = Math.Max(Peak, Value);
            return spread >= Settings.TearSpread;
        }

        // After a hand lets go without a tear.
        public void Fall(float dt) => Value = Math.Max(0f, Value - Settings.StrainFall * dt);

        // The larger of the drawn hands' and the real controllers' growth apart, so a hand stopped by a wall still counts.
        public static float Spread(float drawnNow, float drawnStart, float realNow, float realStart, float scale) =>
            Math.Max(0f, Math.Max(drawnNow - drawnStart, realNow - realStart)) / Math.Max(1e-4f, scale);

        // Which part two grips on the same player pull apart. One on the torso: the other hand's part tears (both on the torso
        // tears the torso). Both on one arm: it tears between the hands, at the elbow when one holds
        // the upper arm and the other the forearm, else at the joint the outer hand's part tears at. Both on the head tear it.
        // Arms of both sides, or the head and an arm, only hold. puller is the hand (0 or 1) whose part tears; aOuter: hand a
        // holds further from that part's root (shoulder or neck) than hand b; decide it once per pair, it flips frame to frame.
        public static bool Pulls(Part a, Part b, bool aOuter, out Part pulled, out int puller)
        {
            pulled = Part.Body;
            puller = 1;
            if (a == Part.Body) { pulled = b; puller = 1; return true; }
            if (b == Part.Body) { pulled = a; puller = 0; return true; }
            if (a == Part.Head || b == Part.Head)
            {
                if (a != b) return false;
                pulled = Part.Head;
                puller = aOuter ? 0 : 1;
                return true;
            }
            if (BodyState.IsLeft(a) != BodyState.IsLeft(b)) return false;
            if (a != b) { puller = BodyState.IsForearm(a) ? 0 : 1; pulled = puller == 0 ? a : b; return true; }
            pulled = a;
            puller = aOuter ? 0 : 1;
            return true;
        }

        // Whether a hand holding `held` loses its hold when `torn` comes off (then it takes the piece instead).
        public static bool Loses(Part held, Part torn) =>
            torn == Part.Body || held == torn
            || (BodyState.IsArm(torn) && !BodyState.IsForearm(torn) && BodyState.IsForearm(held) && BodyState.IsLeft(held) == BodyState.IsLeft(torn));
    }
}

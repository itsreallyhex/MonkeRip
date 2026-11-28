using UnityEngine;

namespace MonkeRip
{
    // Capsule maths, no game calls.
    public static class Shapes
    {
        public static Vector3 ClosestOnSegment(Vector3 p, Vector3 a, Vector3 b)
        {
            Vector3 ab = b - a;
            float t = ab.sqrMagnitude < 1e-6f ? 0f : Mathf.Clamp01(Vector3.Dot(p - a, ab) / ab.sqrMagnitude);
            return a + ab * t;
        }

        // Negative inside, so where a thin limb overlaps the body, the limb wins near its own middle.
        public static float CapsuleDistance(Vector3 p, Vector3 a, Vector3 b, float radius) =>
            Vector3.Distance(p, ClosestOnSegment(p, a, b)) - radius;

        // How strongly a hand is on a part, lower wins: being inside anything beats being near anything; inside, the part whose
        // axis the hand is closer to for its size wins (an arm against the body is taken near its own middle, the body anywhere
        // else); outside, the nearest surface wins. So a hand touching the torso is never handed the arm beside it.
        public static float Rank(float distance, float radius) => distance < 0f ? distance / Mathf.Max(1e-4f, radius) : distance;

        // The surface point nearest p, or p itself when inside.
        public static Vector3 CapsuleSurface(Vector3 p, Vector3 a, Vector3 b, float radius)
        {
            Vector3 c = ClosestOnSegment(p, a, b), outward = p - c;
            return outward.magnitude <= radius ? p : c + outward.normalized * radius;
        }
    }
}

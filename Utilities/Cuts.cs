using UnityEngine;

namespace MonkeRip
{
    // Where a body tears. No game calls.
    public static class Cuts
    {
        // at: between your hands; axis: hand to hand; low/high: the torso's height range along up.
        // The cut lies across the axis (hands side by side split left/right, one above the other top/bottom) and stays in the
        // middle of the torso's height. No axis (a blast later) cuts level.
        public static void Plane(Vector3 at, Vector3 axis, Vector3 up, float low, float high, out Vector3 point, out Vector3 normal)
        {
            float h = Vector3.Dot(at, up);
            float kept = Mathf.Clamp(h, low + (high - low) * Settings.CutLow, low + (high - low) * Settings.CutHigh);
            point = at + up * (kept - h);
            normal = axis.sqrMagnitude < 1e-8f ? up : axis.normalized;
            if (Vector3.Dot(normal, up) < 0f) normal = -normal;
        }

        public static bool Above(Vector3 p, Vector3 point, Vector3 normal) => Vector3.Dot(p - point, normal) >= 0f;
    }
}

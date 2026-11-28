using UnityEngine;

namespace MonkeRip
{
    // Rules for torn parts. No game calls.
    public static class Limp
    {
        // Which link of a torn arm a mesh bone moves with. A whole arm: 0 upper arm (with the shoulder and anything off the arm),
        // 1 forearm, 2 hand and fingers. A forearm piece has no upper arm: 0 forearm (with the elbow), 1 hand and fingers.
        public static int LinkOf(string bone, bool wholeArm)
        {
            bool onArm = bone.Contains(".L") || bone.Contains(".R");
            bool upper = !onArm || bone.StartsWith("shoulder") || bone.StartsWith("upper_arm");
            bool fore = bone.StartsWith("forearm");
            if (wholeArm) return upper ? 0 : fore ? 1 : 2;
            return upper || fore ? 0 : 1;
        }

        // The elbow's limits around its bend axis, measured from how bent it is now: straight is the floor, ElbowMax the ceiling.
        public static void ElbowLimits(float bentNow, out float low, out float high)
        {
            float b = Mathf.Clamp(bentNow, 0f, Settings.ElbowMax);
            low = -b;
            high = Settings.ElbowMax - b;
        }

        // A let-go piece keeps the speed its own swing gave it, only capped.
        public static Vector3 Throw(Vector3 velocity) => Vector3.ClampMagnitude(velocity, Settings.MaxThrow);

        public static bool Still(float moved, float turned) => moved < Settings.SettleDistance && turned < Settings.SettleAngle;

        // The spin that lays a dropped torso half down: its long axis (along) turned toward the floor's plane, toward where it
        // was pushed if it stands upright, else toward where it faces.
        public static Vector3 FlatSpin(Vector3 along, Vector3 pushed, Vector3 facing)
        {
            Vector3 flat = Vector3.ProjectOnPlane(along, Vector3.up);
            Vector3 way = Vector3.ProjectOnPlane(pushed, Vector3.up);
            if (along.y > 0.3f && way.sqrMagnitude > 1e-4f) flat = way;
            if (flat.sqrMagnitude < 1e-4f) flat = Vector3.ProjectOnPlane(facing, Vector3.up);
            Vector3 axis = Vector3.Cross(along, flat);
            if (flat.sqrMagnitude < 1e-8f || axis.sqrMagnitude < 1e-6f) return Vector3.zero;
            return axis.normalized * Mathf.Min(Vector3.Angle(along, flat) * Mathf.Deg2Rad * Settings.FlatRate, Settings.MaxFlatSpin);
        }
    }
}

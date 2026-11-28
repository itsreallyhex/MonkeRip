using UnityEngine;

namespace MonkeRip
{
    // Punch and wound rules (GILLA's numbers). No game calls.
    public static class Blows
    {
        // A hand's speed for a punch: the larger of the drawn hand and the real controller (a hand stopped by the body still counts).
        public static float Speed(Vector3 drawn, Vector3 real) => Mathf.Max(drawn.magnitude, real.magnitude);

        // The top speed of the last PunchPeakSeconds: a fist slows as it lands, so the frame it touches is too late to measure.
        public static float Peak(float peak, float peakAt, float speed, float now, out float newPeakAt)
        {
            newPeakAt = peakAt;
            if (now - peakAt > Settings.PunchPeakSeconds) peak = 0f;
            if (speed >= peak) { peak = speed; newPeakAt = now; }
            return peak;
        }

        // A free punch's knock: along the flat swing (away from you when the swing is mostly up or down), 2.5-4.5 m/s by how hard,
        // plus the dummy's own flat speed, capped, halved if it is already down, plus a little up. In m/s x avatar size.
        public static Vector3 Knock(Vector3 swing, Vector3 own, Vector3 away, bool down, float scale)
        {
            Vector3 flat = Vector3.ProjectOnPlane(swing, Vector3.up);
            if (flat.magnitude < 0.5f * swing.magnitude) flat = Vector3.ProjectOnPlane(away, Vector3.up);
            if (flat.sqrMagnitude < 1e-8f) flat = Vector3.forward;
            float hard = Mathf.InverseLerp(Settings.FreePunchSpeed, Settings.FreePunchSpeed * 3f, swing.magnitude / scale);
            Vector3 v = flat.normalized * (Mathf.Lerp(Settings.PushMin, Settings.PushMax, hard) * scale) + Vector3.ProjectOnPlane(own, Vector3.up);
            v = Vector3.ClampMagnitude(v, Settings.PushCap * scale);
            if (down) v *= 0.5f;
            return v + Vector3.up * (Settings.PushUp * scale);
        }

        // What a dummy's part hitting the world at `speed` into the surface breaks off: hard enough, the arm or head
        // that hit; very hard, the whole body splits, whatever hit. Null: nothing.
        public static Part? Breaks(Part hit, float speed, float scale)
        {
            if (speed >= Settings.ImpactSplit * scale) return Part.Body;
            if (speed >= Settings.ImpactTear * scale && hit != Part.Body) return hit;
            return null;
        }

        // How hard a dummy's landing counts: the hit at the contact, never more than the whole body was moving into the surface. A
        // loose arm or head whips faster than the body falls (a dummy landing on its hand lost its head).
        public static float Landing(float into, Vector3 bodyVelocity, Vector3 normal) => Mathf.Min(into, Mathf.Abs(Vector3.Dot(bodyVelocity, normal)));

        // A landing's thud (GILLA): silent under LandQuiet m/s into the surface, full at LandFull, never under LandMin once heard;
        // the second and third of one run of bounces at half volume, none after (heard: how many this run already played).
        public static float LandVolume(float into, int heard)
        {
            if (into < Settings.LandQuiet || heard >= Settings.LandMax) return 0f;
            float v = Mathf.Lerp(Settings.LandMin, 1f, Mathf.InverseLerp(Settings.LandQuiet, Settings.LandFull, into));
            return heard > 0 ? v * 0.5f : v;
        }

        // A new hit this close to an old wound grows that wound instead of making a new one.
        public static bool Joins(float distance, float radius) => distance < Settings.WoundNear * radius;

        public static float Grow(float radius, float first) => Mathf.Min(radius * Settings.WoundGrow, first * Settings.WoundMaxGrow);
    }
}

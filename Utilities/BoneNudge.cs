using System.Collections.Generic;
using UnityEngine;

namespace MonkeRip
{
    // Draws a bone moved (or stretched) each frame, whether or not the game re-poses it, and puts it back when no longer nudged.
    public static class BoneNudge
    {
        sealed class Entry { public Vector3 Rest, Written; public bool Touched; }

        static readonly Dictionary<Transform, Entry> moved = new Dictionary<Transform, Entry>(), scaled = new Dictionary<Transform, Entry>();
        static readonly List<Transform> done = new List<Transform>();

        public static void Nudge(Transform t, Vector3 worldOffset)
        {
            if (t == null || t.parent == null) return;
            Vector3 rest = Rest(moved, t, t.localPosition);
            t.localPosition = rest + t.parent.InverseTransformVector(worldOffset);
            Wrote(moved, t, t.localPosition);
        }

        // Longer by `amount` (0.1 = 10 %) along whichever of its own axes lies closest to worldAxis.
        public static void Stretch(Transform t, Vector3 worldAxis, float amount)
        {
            if (t == null || worldAxis.sqrMagnitude < 1e-8f) return;
            Vector3 rest = Rest(scaled, t, t.localScale), v = t.InverseTransformDirection(worldAxis), s = rest;
            float ax = Mathf.Abs(v.x), ay = Mathf.Abs(v.y), az = Mathf.Abs(v.z);
            if (ax >= ay && ax >= az) s.x *= 1f + amount; else if (ay >= az) s.y *= 1f + amount; else s.z *= 1f + amount;
            t.localScale = s;
            Wrote(scaled, t, s);
        }

        // The world offset a bone is drawn with right now, so code measuring the body can take it back out.
        public static Vector3 Applied(Transform t)
        {
            Entry e;
            if (t == null || !moved.TryGetValue(t, out e) || !Same(t.localPosition, e.Written)) return Vector3.zero;
            return t.parent.TransformVector(e.Written - e.Rest);
        }

        // Call once a frame after all nudges.
        public static void ReleaseUntouched()
        {
            Sweep(moved, false);
            Sweep(scaled, true);
        }

        public static void ReleaseAll()
        {
            foreach (var kv in moved) Restore(kv.Key, kv.Value, false);
            foreach (var kv in scaled) Restore(kv.Key, kv.Value, true);
            moved.Clear();
            scaled.Clear();
        }

        // The rest value, re-read when something other than us changed it since our last write.
        static Vector3 Rest(Dictionary<Transform, Entry> map, Transform t, Vector3 now)
        {
            Entry e;
            if (!map.TryGetValue(t, out e)) { e = new Entry { Rest = now }; map[t] = e; }
            else if (!Same(now, e.Written)) e.Rest = now;
            return e.Rest;
        }

        static void Wrote(Dictionary<Transform, Entry> map, Transform t, Vector3 value)
        {
            Entry e = map[t];
            e.Written = value;
            e.Touched = true;
        }

        static void Sweep(Dictionary<Transform, Entry> map, bool scale)
        {
            done.Clear();
            foreach (var kv in map)
            {
                if (kv.Value.Touched) { kv.Value.Touched = false; continue; }
                Restore(kv.Key, kv.Value, scale);
                done.Add(kv.Key);
            }
            foreach (var t in done) map.Remove(t);
        }

        static void Restore(Transform t, Entry e, bool scale)
        {
            if (t == null) return;
            if (scale) { if (Same(t.localScale, e.Written)) t.localScale = e.Rest; }
            else if (Same(t.localPosition, e.Written)) t.localPosition = e.Rest;
        }

        static bool Same(Vector3 a, Vector3 b) => (a - b).sqrMagnitude < 1e-10f;
    }
}

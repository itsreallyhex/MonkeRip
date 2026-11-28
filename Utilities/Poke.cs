using System;
using UnityEngine;

namespace MonkeRip
{
    // Presses on a flat panel from where a fingertip is, in the panel's own space (metres; the panel lies at z = 0 and faces -Z, so
    // in front of it z is negative). A press is the fingertip crossing a plane just in front of the panel while moving into it,
    // quickly or after hovering in front first: a finger resting or sliding along the surface does not press. From the Valyx Camera
    // tablet, tuned there in a headset. No game calls.
    public sealed class Poke
    {
        public float PlaneZ = -0.005f;        // the press plane, 5 mm in front of the surface
        public float MinSpeed = 0.15f;        // m/s into the panel for a quick poke
        public float HoverDepth = 0.01f;      // or: hovered at least this far in front first
        public float ReleaseFront = 0.012f;   // touching ends this far back out (3.5 cm made the next tap fail in a headset)
        public float ReleaseBehind = 0.06f;   // ...or this far through
        public float Margin = 0.015f;         // outside the edges that still counts (3 cm caught crossings beside the holding hand)

        bool hasLast;
        Vector3 last;
        float maxFront;   // the farthest in front the finger has been since it was last behind the plane

        public bool Touching { get; private set; }
        public Vector2 Point { get; private set; }   // where the finger crossed, at a press
        public string Rejected { get; private set; }  // a crossing too slow and without hovering first, for the log

        public bool Step(Vector3 p, float dt, float halfWidth, float halfHeight)
        {
            bool inside = Mathf.Abs(p.x) <= halfWidth + Margin && Mathf.Abs(p.y) <= halfHeight + Margin;
            bool pressed = false;
            Rejected = null;

            if (Touching)
            {
                if (!inside || p.z < -ReleaseFront || p.z > ReleaseBehind) Touching = false;
                else Point = new Vector2(p.x, p.y);
            }
            else if (hasLast && last.z < PlaneZ && p.z >= PlaneZ && inside)
            {
                float speed = dt > 0f ? (p.z - last.z) / dt : 0f;
                if (speed >= MinSpeed || maxFront >= HoverDepth)
                {
                    float t = (PlaneZ - last.z) / Math.Max(1e-6f, p.z - last.z);
                    Vector3 hit = last + (p - last) * t;   // where it crossed, so a fast poke cannot skip a button
                    Point = new Vector2(hit.x, hit.y);
                    Touching = true;
                    pressed = true;
                }
                else Rejected = "speed " + speed.ToString("0.00") + " m/s, hovered " + (maxFront * 100f).ToString("0.0") + " cm in front";
            }

            if (p.z >= PlaneZ) maxFront = 0f;
            else if (inside) maxFront = Math.Max(maxFront, -p.z);
            else maxFront = 0f;
            last = p;
            hasLast = true;
            return pressed;
        }

        public void Reset()
        {
            hasLast = false;
            Touching = false;
            maxFront = 0f;
        }
    }
}

using System.Collections.Generic;
using UnityEngine;

namespace MonkeRip
{
    // How dummies and pieces touch the world and each other (they slid, rolled, and a dummy swallowed its own arm).
    public static class Ground
    {
        static PhysicsMaterial grip;
        static readonly List<Collider[]> waiting = new List<Collider[]>();
        static float nextCheck;

        static PhysicsMaterial Grip
        {
            get
            {
                if (grip != null) return grip;
                grip = new PhysicsMaterial("MonkeRip grip")
                {
                    dynamicFriction = Settings.GroundFriction, staticFriction = Settings.GroundFriction * 1.2f, bounciness = 0f,
                    frictionCombine = PhysicsMaterialCombine.Maximum, bounceCombine = PhysicsMaterialCombine.Minimum   // the map's slippery floors do not win
                };
                return grip;
            }
        }

        static PhysicsMaterial slick;

        // While held a thing slides along what it brushes instead of catching on it (spinning with one, it snagged
        // on the floor and the world and whipped round). Minimum combine, so a grippy map surface does not win.
        public static void Held(Rigidbody[] bodies, bool held)
        {
            if (held && slick == null)
                slick = new PhysicsMaterial("MonkeRip held")
                {
                    dynamicFriction = Settings.HeldFriction, staticFriction = Settings.HeldFriction, bounciness = 0f,
                    frictionCombine = PhysicsMaterialCombine.Minimum, bounceCombine = PhysicsMaterialCombine.Minimum
                };
            foreach (var b in bodies)
                if (b != null)
                    foreach (var c in b.GetComponentsInChildren<Collider>())
                        if (c.attachedRigidbody == b) c.sharedMaterial = held ? slick : Grip;
        }

        // Floors, walls and every other dummy or piece; never hands or players.
        public static void Setup(Collider c, int walk)
        {
            int mask = walk | (1 << Layers.Debris);
            c.includeLayers = mask;
            c.excludeLayers = ~mask;
            c.sharedMaterial = Grip;
        }

        // Call once a thing's colliders and its own ignored pairs are set: whatever they overlap now starts ignored and is
        // turned on once apart, so an arm resting on the body at spawn, or a piece made inside its body, is not flung out.
        public static void Arrive(Collider[] made)
        {
            var seen = new HashSet<Collider>(made);
            int before = waiting.Count;
            foreach (var c in made)
            {
                if (c == null) continue;
                Bounds b = c.bounds;
                foreach (var o in Physics.OverlapBox(b.center, b.extents, Quaternion.identity, 1 << Layers.Debris, QueryTriggerInteraction.Ignore))
                {
                    if (o == c || o.attachedRigidbody == c.attachedRigidbody || Physics.GetIgnoreCollision(c, o)) continue;
                    if (seen.Contains(o) && System.Array.IndexOf(made, o) < System.Array.IndexOf(made, c)) continue;   // each pair once
                    if (!Apart(c, o)) { Physics.IgnoreCollision(c, o, true); waiting.Add(new[] { c, o }); }
                }
            }
            if (waiting.Count > before) LogManager.Info((waiting.Count - before) + " overlapping pairs wait to collide until apart");
        }

        static bool Apart(Collider a, Collider b)
        {
            Vector3 dir; float dist;
            return !Physics.ComputePenetration(a, a.transform.position, a.transform.rotation, b, b.transform.position, b.transform.rotation, out dir, out dist);
        }

        public static void Tick()
        {
            if (Time.time < nextCheck || waiting.Count == 0) return;
            nextCheck = Time.time + 0.1f;
            for (int i = waiting.Count - 1; i >= 0; i--)
            {
                Collider a = waiting[i][0], b = waiting[i][1];
                if (a == null || b == null) { waiting.RemoveAt(i); continue; }
                if (!Apart(a, b)) continue;
                Physics.IgnoreCollision(a, b, false);
                waiting.RemoveAt(i);
                LogManager.Info(a.name + " and " + b.name + " now collide");
            }
        }

        public static void Clear() => waiting.Clear();
    }

    // On every dummy and piece body: while it touches the floor and is not held, its roll about its own long axis dies out (a
    // capsule has no rolling resistance) and once slow it settles; in the air and when tipping over it moves freely.
    public sealed class GroundDrag : MonoBehaviour
    {
        Rigidbody body;
        float touched = -1f;
        int walk;

        void Awake()
        {
            body = GetComponent<Rigidbody>();
            walk = GorillaLocomotion.GTPlayer.hasInstance ? GorillaLocomotion.GTPlayer.Instance.locomotionEnabledLayers.value : 1;
        }

        void OnCollisionStay(Collision c) { if ((walk & (1 << c.gameObject.layer)) != 0) touched = Time.time; }
        void OnCollisionEnter(Collision c) => OnCollisionStay(c);

        void FixedUpdate()
        {
            if (body == null || body.isKinematic || Time.time - touched > 0.1f || HandHold.Holds(body)) return;
            float dt = Time.fixedDeltaTime;
            Vector3 w = body.angularVelocity;
            w -= Vector3.Project(w, transform.up) * Mathf.Min(1f, Settings.RollDrag * dt);   // capsules lie along their own up
            if (body.linearVelocity.magnitude < Settings.SettleSpeed && w.magnitude < Settings.SettleSpin)
            {
                float keep = 1f - Mathf.Min(1f, Settings.SettleDrag * dt);
                w *= keep;
                body.linearVelocity = new Vector3(body.linearVelocity.x * keep, body.linearVelocity.y, body.linearVelocity.z * keep);
            }
            body.angularVelocity = w;
        }
    }
}

using UnityEngine;

namespace MonkeRip
{
    // Something held by your hand, by physics only (a firm hold felt forced and jumped back in VR): an
    // invisible anchor follows the hand and turns with it, and the held body hangs from it on a stiff joint at the spot you
    // grabbed, pulled toward the hand's turn by a soft spring (fully free, a held limb spun in place). So it
    // follows your wrist loosely, sags and swings, its other parts flop on their own, walls stop it, and let go it keeps its speed.
    public static class HandHold
    {
        sealed class Grip
        {
            public Rigidbody Anchor, Body; public Rigidbody[] All; public ConfigurableJoint Joint; public float Since;
            public Vector3 Target, Before; public Quaternion Turn, TurnBefore; public float At, BeforeAt;   // the hand this frame and the one before
        }

        static readonly Grip[] holds = new Grip[2];

        public static bool Holding(bool left) { Grip h = holds[left ? 0 : 1]; return h != null && h.Body != null; }

        public static Rigidbody Body(bool left) { Grip h = holds[left ? 0 : 1]; return h != null ? h.Body : null; }

        public static float HeldFor(bool left) { Grip h = holds[left ? 0 : 1]; return h != null ? Time.time - h.Since : 0f; }

        public static bool Holds(Rigidbody body) => body != null && ((holds[0] != null && holds[0].Body == body) || (holds[1] != null && holds[1].Body == body));

        // Held at `at`; `all` and `mass` are everything that hangs off it (the whole dummy, the whole piece), so a heavy thing is as
        // firm as a light one, and all of it slides while held (Ground.Held).
        public static void Hold(bool left, Rigidbody body, Vector3 at, Vector3 hand, float mass, Rigidbody[] all)
        {
            Release(left);
            Ground.Held(all, true);
            Quaternion turn = Turn(left);
            var go = new GameObject("MonkeRip hand anchor");
            go.transform.SetPositionAndRotation(hand, turn);
            var anchor = go.AddComponent<Rigidbody>();
            anchor.isKinematic = true;
            body.isKinematic = false;
            var joint = body.gameObject.AddComponent<ConfigurableJoint>();
            joint.autoConfigureConnectedAnchor = false;
            joint.connectedBody = anchor;
            joint.anchor = body.transform.InverseTransformPoint(at);
            joint.connectedAnchor = Quaternion.Inverse(turn) * (at - hand);
            float m = Mathf.Max(0.1f, mass), w = Settings.HoldRate;
            var drive = new JointDrive { positionSpring = m * w * w, positionDamper = 2f * m * w * Settings.HoldDamping, maximumForce = m * Settings.HoldMaxAccel };
            joint.xDrive = joint.yDrive = joint.zDrive = drive;
            // Toward the turn it had against the hand when grabbed; sized by how far its weight hangs from the grip, so a held
            // forearm and a held dummy follow the wrist alike. The torque stops growing past a radian, so it sags rather than snaps.
            float r = Mathf.Max(Settings.HoldTurnArm, Vector3.Distance(at, body.worldCenterOfMass)), wt = Settings.HoldTurnRate, inertia = m * r * r;
            joint.rotationDriveMode = RotationDriveMode.Slerp;
            joint.slerpDrive = new JointDrive { positionSpring = inertia * wt * wt, positionDamper = 2f * inertia * wt * Settings.HoldTurnDamping, maximumForce = inertia * wt * wt };
            holds[left ? 0 : 1] = new Grip { Anchor = anchor, Body = body, All = all, Joint = joint, Since = Time.time,
                Target = hand, Before = hand, Turn = turn, TurnBefore = turn, At = Time.time, BeforeAt = Time.time };
        }

        static Quaternion Turn(bool left)
        {
            VRRig mine = ArmUtilities.LocalRig;
            return mine != null ? ArmUtilities.HandTurn(mine, left) : Quaternion.identity;
        }

        public static void Move(bool left, Vector3 hand)
        {
            Grip h = holds[left ? 0 : 1];
            if (h == null || Time.time <= h.At) return;   // once a frame
            h.Before = h.Target; h.TurnBefore = h.Turn; h.BeforeAt = h.At;
            h.Target = hand; h.Turn = Turn(left); h.At = Time.time;
        }

        // How far past the newest hand pose the anchor goes at this physics step: physics can run several steps a frame (a
        // dropped frame in VR, every frame headless), and an anchor parked on last frame's pose drags a fast-moving hold in jumps.
        // At most one frame ahead along the hand's own motion; jumps no hand makes (a snap turn, a teleport) are not carried on.
        static float Ahead(Grip h)
        {
            float span = h.At - h.BeforeAt;
            if (span < 1e-4f) return 1f;
            if ((h.Target - h.Before).magnitude / span > 15f || Quaternion.Angle(h.TurnBefore, h.Turn) * Mathf.Deg2Rad / span > 20f) return 1f;
            return Mathf.Clamp(1f + (Time.fixedTime - h.At) / span, 1f, 2f);
        }

        public static void Release(bool left)
        {
            Grip h = holds[left ? 0 : 1];
            if (h == null) return;
            if (h.Joint != null) Object.Destroy(h.Joint);
            if (h.Anchor != null) Object.Destroy(h.Anchor.gameObject);
            holds[left ? 0 : 1] = null;
            Grip other = holds[left ? 1 : 0];
            bool stillHeld = false;
            if (other != null) foreach (var b in h.All) stillHeld |= b != null && System.Array.IndexOf(other.All, b) >= 0;
            if (!stillHeld) Ground.Held(h.All, false);
        }

        public static void FixedTick()
        {
            float glide = Mathf.Exp(-Settings.GlideRate * Time.fixedDeltaTime);
            for (int i = 0; i < 2; i++)
            {
                Grip h = holds[i];
                if (h == null || h.Anchor == null) continue;
                float k = Ahead(h);
                h.Anchor.MovePosition(Vector3.LerpUnclamped(h.Before, h.Target, k));
                h.Anchor.MoveRotation(Quaternion.SlerpUnclamped(h.TurnBefore, h.Turn, k));
                if (h.Joint != null) h.Joint.connectedAnchor *= glide;   // the held spot slides into the hand, no pop
            }
        }
    }
}

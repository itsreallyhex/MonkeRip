using System.Collections.Generic;
using GorillaLocomotion;
using UnityEngine;

namespace MonkeRip
{
    // A limp body from the avatar's own pose (from Valyx Impact). The avatar is put on the bodies each frame, and the game
    // sends the avatar, so every player sees it fall, modded or not. The view follows a little behind and above.
    public sealed class Ragdoll
    {
        public static Ragdoll Active;

        GameObject root;
        Rigidbody torso, head, upperL, foreL, upperR, foreR;
        Quaternion rigRot, headRot, handRotL, handRotR;
        Vector3 handPosL, handPosR, followOffset;
        float standHeight;
        GTPlayer player;
        readonly List<KeyValuePair<GameObject, int>> layers = new List<KeyValuePair<GameObject, int>>();
        readonly List<Rigidbody> parts = new List<Rigidbody>();

        public static Ragdoll Begin(VRRig rig, GTPlayer p, Vector3 velocity)
        {
            var d = new Ragdoll { player = p };
            d.Build(rig, velocity);
            Active = d;
            return d;
        }

        void Build(VRRig rig, Vector3 velocity)
        {
            float k = Mathf.Max(0.2f, player.scale);
            int layer = Layers.Debris;
            root = new GameObject("MonkeRip body");
            Transform rt = rig.transform;
            Vector3 up = rt.up;

            Vector3 headPos = rig.head.rigTarget.position;
            Vector3 handL = rig.leftHand.rigTarget.position, handR = rig.rightHand.rigTarget.position;

            torso = Part("torso", rt.position, rt.rotation, layer, 20f);
            var tc = torso.gameObject.AddComponent<CapsuleCollider>();
            tc.radius = 0.2f * k; tc.height = 0.62f * k; tc.center = new Vector3(0f, -0.08f * k, 0f);
            torso.collisionDetectionMode = CollisionDetectionMode.ContinuousDynamic;

            head = Part("head", headPos, rig.head.rigTarget.rotation, layer, 4f);
            head.gameObject.AddComponent<SphereCollider>().radius = 0.15f * k;
            Joint(head, torso, Vector3.Lerp(headPos, rt.position, 0.55f), up, 25f, 35f, 35f);

            ArmChain(true, ArmUtilities.Shoulder(rig, true), handL, up, k, layer, rig.leftHand.rigTarget, out upperL, out foreL, out handPosL, out handRotL);
            ArmChain(false, ArmUtilities.Shoulder(rig, false), handR, up, k, layer, rig.rightHand.rigTarget, out upperR, out foreR, out handPosR, out handRotR);

            rigRot = Quaternion.Inverse(torso.rotation) * rt.rotation;
            headRot = Quaternion.Inverse(head.rotation) * rig.head.rigTarget.rotation;

            var rng = new System.Random(System.Environment.TickCount);
            foreach (var r in parts)
            {
                r.linearVelocity = velocity * (0.9f + (float)rng.NextDouble() * 0.2f);
                r.angularVelocity = new Vector3((float)rng.NextDouble() - 0.5f, (float)rng.NextDouble() - 0.5f, (float)rng.NextDouble() - 0.5f) * 4f;
            }
            IgnorePlayer();

            RaycastHit hit;
            Vector3 eye = player.headCollider.transform.position;
            standHeight = Physics.Raycast(eye, Vector3.down, out hit, 4f * k, player.locomotionEnabledLayers.value, QueryTriggerInteraction.Ignore)
                ? Mathf.Clamp(hit.distance, 0.3f * k, 2.5f * k) : 0.75f * k;
            Vector3 flat = Vector3.ProjectOnPlane(player.headCollider.transform.forward, Vector3.up);
            if (flat.sqrMagnitude < 0.01f) flat = Vector3.forward;
            followOffset = (-flat.normalized * 2.4f + Vector3.up * 1.3f) * k;

            player.disableMovement = true;
            player.SetGravityOverride(root, null);
            ShowOwnHead(rig, true);
        }

        void ArmChain(bool left, Vector3 shoulder, Vector3 hand, Vector3 up, float k, int layer, Transform target,
            out Rigidbody upper, out Rigidbody fore, out Vector3 handPos, out Quaternion handRot)
        {
            Vector3 elbow = Vector3.Lerp(shoulder, hand, 0.5f) - up * 0.06f * k;
            upper = Limb(left ? "upper arm L" : "upper arm R", shoulder, elbow, 0.06f * k, layer, 2.5f);
            fore = Limb(left ? "forearm L" : "forearm R", elbow, hand, 0.055f * k, layer, 2f);
            Joint(upper, torso, shoulder, (elbow - shoulder).normalized, 60f, 90f, 70f);
            Joint(fore, upper, elbow, Vector3.Cross(up, hand - shoulder).normalized, 5f, 70f, 10f);
            handPos = fore.transform.InverseTransformPoint(target.position);
            handRot = Quaternion.Inverse(fore.rotation) * target.rotation;
        }

        Rigidbody Limb(string name, Vector3 a, Vector3 b, float radius, int layer, float mass)
        {
            Vector3 axis = b - a;
            float len = Mathf.Max(0.05f, axis.magnitude);
            var r = Part(name, (a + b) * 0.5f, Quaternion.FromToRotation(Vector3.up, axis.sqrMagnitude > 1e-6f ? axis.normalized : Vector3.up), layer, mass);
            var c = r.gameObject.AddComponent<CapsuleCollider>();
            c.radius = radius; c.height = len + radius * 2f; c.direction = 1;
            return r;
        }

        Rigidbody Part(string name, Vector3 pos, Quaternion rot, int layer, float mass)
        {
            var go = new GameObject(name) { layer = layer };
            go.transform.SetParent(root.transform, false);
            go.transform.SetPositionAndRotation(pos, rot);
            var r = go.AddComponent<Rigidbody>();
            r.mass = mass;
            r.linearDamping = 0.05f;
            r.angularDamping = 0.8f;
            r.interpolation = RigidbodyInterpolation.Interpolate;
            r.maxDepenetrationVelocity = 3f;
            parts.Add(r);
            return r;
        }

        static void Joint(Rigidbody child, Rigidbody parent, Vector3 at, Vector3 axis, float twist, float swing1, float swing2)
        {
            var j = child.gameObject.AddComponent<CharacterJoint>();
            j.connectedBody = parent;
            j.anchor = child.transform.InverseTransformPoint(at);
            j.axis = child.transform.InverseTransformDirection(axis);
            Vector3 swing = Vector3.Cross(axis, Vector3.forward);
            j.swingAxis = child.transform.InverseTransformDirection(swing.sqrMagnitude > 0.01f ? swing : Vector3.right);
            j.lowTwistLimit = new SoftJointLimit { limit = -twist };
            j.highTwistLimit = new SoftJointLimit { limit = twist };
            j.swing1Limit = new SoftJointLimit { limit = swing1 };
            j.swing2Limit = new SoftJointLimit { limit = swing2 };
            j.enableProjection = true;
            j.enablePreprocessing = false;
        }

        void IgnorePlayer()
        {
            var mine = new List<Collider>();
            foreach (var r in parts) mine.AddRange(r.GetComponents<Collider>());
            foreach (var c in player.GetComponentsInChildren<Collider>(true))
                foreach (var m in mine) Physics.IgnoreCollision(c, m, true);
            if (GorillaTagger.hasInstance)
                foreach (var c in GorillaTagger.Instance.GetComponentsInChildren<Collider>(true))
                    foreach (var m in mine) Physics.IgnoreCollision(c, m, true);
        }

        // In first person the avatar's own head is drawn only for mirrors; seen from outside it must be drawn too.
        void ShowOwnHead(VRRig rig, bool show)
        {
            if (show)
            {
                Camera cam = Camera.main;
                if (cam == null) return;
                foreach (var r in rig.GetComponentsInChildren<Renderer>(true))
                {
                    int l = r.gameObject.layer;
                    if ((cam.cullingMask & (1 << l)) != 0) continue;
                    layers.Add(new KeyValuePair<GameObject, int>(r.gameObject, l));
                    r.gameObject.layer = 0;
                }
            }
            else
            {
                foreach (var kv in layers) if (kv.Key != null) kv.Key.layer = kv.Value;
                layers.Clear();
            }
        }

        // Runs right after the game has posed the avatar for this frame.
        public void Pose(VRRig rig)
        {
            if (torso == null) return;
            rig.transform.SetPositionAndRotation(torso.position, torso.rotation * rigRot);
            rig.head.rigTarget.rotation = head.rotation * headRot;
            rig.leftHand.rigTarget.SetPositionAndRotation(foreL.transform.TransformPoint(handPosL), foreL.rotation * handRotL);
            rig.rightHand.rigTarget.SetPositionAndRotation(foreR.transform.TransformPoint(handPosR), foreR.rotation * handRotR);
        }

        public void Tick()
        {
            if (torso == null || player == null) return;
            Vector3 eye = player.headCollider.transform.position;
            Vector3 v = (torso.position + followOffset - eye) * 6f;
            if (v.magnitude > 50f) v = v.normalized * 50f;
            player.SetPlayerVelocity(v);
        }

        public void End()
        {
            Active = null;
            if (player != null && torso != null)
            {
                Vector3 c = torso.position;
                RaycastHit hit;
                float k = Mathf.Max(0.2f, player.scale);
                float y = Physics.Raycast(c + Vector3.up * 0.6f * k, Vector3.down, out hit, 20f, player.locomotionEnabledLayers.value, QueryTriggerInteraction.Ignore)
                    ? hit.point.y + standHeight : c.y + standHeight * 0.5f;
                Vector3 look = Vector3.ProjectOnPlane(c - player.headCollider.transform.position, Vector3.up);
                float yaw = look.sqrMagnitude > 0.01f ? Quaternion.LookRotation(look).eulerAngles.y : player.transform.eulerAngles.y;
                player.TeleportTo(new Vector3(c.x, y, c.z), Quaternion.Euler(0f, yaw, 0f), false, true);
                player.SetPlayerVelocity(Vector3.zero);
            }
            if (GorillaTagger.hasInstance && GorillaTagger.Instance.offlineVRRig != null) ShowOwnHead(GorillaTagger.Instance.offlineVRRig, false);
            if (player != null)
            {
                player.disableMovement = false;
                player.UnsetGravityOverride(root);
            }
            if (root != null) Object.Destroy(root);
            root = null;
            torso = null;
        }
    }
}

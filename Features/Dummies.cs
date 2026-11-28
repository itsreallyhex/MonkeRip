using System.Collections.Generic;
using GorillaLocomotion;
using UnityEngine;

namespace MonkeRip
{
    // Practice dummies on your own screen only: placed with the menu's dummy tool (Placer), cleared with its Clear button.
    // A dummy is a script-free copy of your monkey, physical all over: it stands on the floor, tips
    // over by itself, and is held by the same joint as a torn piece, so it can be lifted, swung and thrown. Ripping it is
    // applied here, nothing is sent.
    public static class Dummies
    {
        const int FirstActor = -1000;     // below any real actor number, and below -1 (the local actor when not in a room)
        const float DownAngle = 60f;      // tilted further than this, it is lying down

        // Bright fur, one each (GILLA).
        static readonly Color[] Fur =
        {
            new Color(1f, 0.5f, 0.1f), new Color(0.15f, 0.4f, 1f), new Color(0.9f, 0.1f, 0.1f), new Color(0.2f, 0.8f, 0.2f),
            new Color(0.6f, 0.2f, 0.9f), new Color(1f, 0.85f, 0.1f), new Color(0.1f, 0.75f, 0.7f), new Color(0.95f, 0.95f, 0.95f)
        };

        sealed class Arm
        {
            public Transform Upper, Fore, Hand;
            public Rigidbody UpperBody, ForeBody;
            public Quaternion UpperOff, ForeOff, HandOff;
            public Vector3 HandAt;
        }

        // A joint that keeps the pose it was left in: Start is the turn between its bodies when made.
        sealed class PoseJoint { public ConfigurableJoint Joint; public Rigidbody Body, Parent; public Quaternion Start; public float Spring, Damper; }

        sealed class Dummy
        {
            public int Actor;
            public float Born, HalvedAt = -1f, StillSince = -1f;
            public bool Limp = true, WasHeld;   // limp at spawn, so it falls over by itself
            public readonly List<PoseJoint> Poses = new List<PoseJoint>();
            public GameObject Body, Record;
            public Rigidbody Root, Head;
            public Transform HeadBone;
            public Quaternion HeadOff;
            public Vector3 HeadAt, NeckOnBody, NeckOnHead, Velocity;
            public VRRig Rig;
            public readonly BodyState State = new BodyState();
            public readonly Arm[] Arms = new Arm[2];
            public readonly List<GameObject> Parts = new List<GameObject>();
            public readonly List<Rigidbody> Bodies = new List<Rigidbody>();
        }

        static readonly List<Dummy> all = new List<Dummy>();
        static int nextActor = FirstActor;

        public static bool Is(int actor) => Get(actor) != null;

        public static byte FlagsOf(int actor)
        {
            Dummy d = Get(actor);
            return d != null ? d.State.Flags : (byte)0;
        }

        public static IEnumerable<int> Actors { get { foreach (var d in all) yield return d.Actor; } }

        // Past its own tipping over after spawning, so its hits on the world count.
        public static bool Settled(int actor)
        {
            Dummy d = Get(actor);
            return d != null && Time.time - d.Born >= Settings.ImpactGrace;
        }

        public static Vector3 VelocityOf(int actor) { Dummy d = Get(actor); return d != null ? d.Velocity : Vector3.zero; }

        // Torso, head or arm: hung from your hand on the hold joint at the touched spot, with the whole dummy's weight.
        public static void Grab(int actor, ArmUtilities.Hit hit, bool left, Vector3 hand)
        {
            Dummy d = Get(actor);
            if (d == null) return;
            Rigidbody target = d.Root;
            if (hit.Part == Part.Head) target = d.Head;
            else if (BodyState.IsArm(hit.Part))
            {
                Arm arm = d.Arms[BodyState.IsLeft(hit.Part) ? 0 : 1];
                target = arm == null ? null : BodyState.IsForearm(hit.Part) ? arm.ForeBody : arm.UpperBody;
            }
            if (target == null) return;
            HandHold.Hold(left, target, target.GetComponent<Collider>().ClosestPoint(hit.Point), hand, Mass(d), d.Bodies.ToArray());
        }

        // A punch lands: the body part nearest `at` takes the blow.
        public static void Push(int actor, Vector3 at, Vector3 impulse)
        {
            Dummy d = Get(actor);
            if (d == null) return;
            Rigidbody best = null;
            float bestDistance = float.MaxValue;
            foreach (var b in d.Bodies)
            {
                if (b == null) continue;
                float dist = Vector3.Distance(b.GetComponent<Collider>().ClosestPoint(at), at);
                if (dist < bestDistance) { bestDistance = dist; best = b; }
            }
            if (best != null) best.AddForceAtPosition(impulse, at, ForceMode.Impulse);
            Loosen(d);
        }

        // A free punch knocks it: every part gets the same change of speed, so it flies as one and falls where it lands.
        public static Vector3 Knock(int actor, Vector3 swing, Vector3 away, float scale)
        {
            Dummy d = Get(actor);
            if (d == null || d.Root == null) return Vector3.zero;
            bool down = Vector3.Angle(d.Root.transform.up, Vector3.up) > DownAngle;
            Vector3 v = Blows.Knock(swing, d.Root.linearVelocity, away, down, scale), change = v - d.Root.linearVelocity;
            foreach (var b in d.Bodies) if (b != null) b.linearVelocity += change;
            Loosen(d);
            return v;
        }

        public static void Lose(int actor, Part part)
        {
            Dummy d = Get(actor);
            if (d == null) return;
            string why = d.State.Lose(part, Time.time);
            LogManager.Info("dummy " + actor + ": " + part + (why == null ? " ripped off" : " not ripped, " + why));
            if (why != null) return;
            // The bodies of what came off go, so nothing invisible keeps flopping or hitting the floor.
            if (part == Part.Body) d.HalvedAt = Time.time;
            else if (part == Part.Head) Drop(d, ref d.Head);
            else
            {
                Arm arm = d.Arms[BodyState.IsLeft(part) ? 0 : 1];
                if (arm == null) return;
                Drop(d, ref arm.ForeBody);
                if (!BodyState.IsForearm(part)) Drop(d, ref arm.UpperBody);
            }
        }

        static void Drop(Dummy d, ref Rigidbody body)
        {
            if (body == null) return;
            d.Bodies.Remove(body);
            Object.Destroy(body.gameObject);
            body = null;
        }

        // Dummies stay torn until cleared: no regrowing, no getting up. A halved one's own body goes once its
        // halves are out (they are made in the same frame's LateUpdate), its halves stay.
        public static void Tick()
        {
            float now = Time.time;
            for (int i = all.Count - 1; i >= 0; i--)
                if (all[i].HalvedAt >= 0f && now - all[i].HalvedAt > 0.5f) Remove(all[i]);
        }

        // The copied bones follow the bodies; hand.L hangs off the rig root (the game's IK places it), so it rides the forearm's end.
        public static void LateTick()
        {
            foreach (var d in all)
            {
                // The head bone sits at the body's middle, so it rides the head ball by position too, not only by turn. Drawn on its
                // neck even where the joint gives under a pull, so a torn end lands on the neck.
                if (d.Head != null && d.HeadBone != null)
                {
                    Vector3 slip = d.Root.transform.TransformPoint(d.NeckOnBody) - d.Head.transform.TransformPoint(d.NeckOnHead);
                    d.HeadBone.SetPositionAndRotation(d.Head.transform.TransformPoint(d.HeadAt) + slip, d.Head.rotation * d.HeadOff);
                }
                foreach (var a in d.Arms)
                {
                    if (a == null || a.UpperBody == null) continue;   // the whole arm is torn: its bones are hidden
                    a.Upper.rotation = a.UpperBody.rotation * a.UpperOff;   // still on after the forearm tore: skipping it froze it
                    if (a.ForeBody == null) continue;
                    a.Fore.rotation = a.ForeBody.rotation * a.ForeOff;
                    a.Hand.SetPositionAndRotation(a.ForeBody.transform.TransformPoint(a.HandAt), a.ForeBody.rotation * a.HandOff);
                }
            }
        }

        // At a root pose (the placer's), or in front of you on the floor when none is given.
        public static void Spawn(Vector3? at = null, Quaternion turn = default(Quaternion))
        {
            VRRig mine = ArmUtilities.LocalRig;
            if (mine == null || mine.mainSkin == null || !GTPlayer.hasInstance) return;
            if (Rip.Instance != null && Rip.Instance.Me.Has(BodyState.Halved)) return;   // your body is hidden then, so the copy would be too

            var d = new Dummy { Actor = nextActor--, Born = Time.time };
            d.Body = CopyWithoutScripts(mine.mainSkin.transform.parent.gameObject);
            SkinnedMeshRenderer skin = null;
            foreach (var r in d.Body.GetComponentsInChildren<SkinnedMeshRenderer>(true)) if (r.name == mine.mainSkin.name) skin = r;
            int walk = GTPlayer.Instance.locomotionEnabledLayers.value;
            if (at.HasValue) d.Body.transform.SetPositionAndRotation(at.Value, turn);
            else Place(d.Body.transform, mine.mainSkin.transform.parent, skin, walk);
            Paint(skin, Fur[Random.Range(0, Fur.Length)]);

            // MonkeRip's code reads a VRRig; this one sits on an object that is never switched on, so VRRig's own code never runs
            // (waking a copied VRRig would make it the game's local player).
            d.Record = new GameObject("MonkeRip dummy record");
            d.Record.SetActive(false);
            d.Record.transform.SetParent(d.Body.transform, false);
            d.Rig = d.Record.AddComponent<VRRig>();
            d.Rig.mainSkin = skin;
            if (d.Rig.leftHand == null) d.Rig.leftHand = new VRMap();
            if (d.Rig.rightHand == null) d.Rig.rightHand = new VRMap();
            d.Rig.leftHand.rigTarget = ArmUtilities.HandBone(d.Rig, true);
            d.Rig.rightHand.rigTarget = ArmUtilities.HandBone(d.Rig, false);
            foreach (bool left in new[] { true, false })   // your own ripped arms and head come back on the copy
                foreach (Transform b in new[] { ArmUtilities.ShoulderBone(d.Rig, left), ArmUtilities.HandBone(d.Rig, left) })
                    if (b != null) b.localScale = Vector3.one;
            if (ArmUtilities.HeadBone(d.Rig) != null) ArmUtilities.HeadBone(d.Rig).localScale = Vector3.one;

            Collider torso = AddTorso(d, skin, walk);
            d.Arms[0] = AddArm(d, true, torso, walk);
            d.Arms[1] = AddArm(d, false, torso, walk);
            AddHead(d, torso, walk);
            var colliders = new List<Collider>();
            foreach (var b in d.Bodies)
            {
                b.solverIterations = Settings.SolverIterations;
                b.solverVelocityIterations = Settings.SolverVelocityIterations;
                var mark = b.gameObject.AddComponent<Impact>();
                mark.Actor = d.Actor;
                mark.Part = PartOf(d, b);
                b.gameObject.AddComponent<GroundDrag>();
                colliders.Add(b.GetComponent<Collider>());
            }
            Ground.Arrive(colliders.ToArray());
            // A standing capsule balances on its round end: a nudge so it falls its own way, not after a random while.
            Vector2 tip = Random.insideUnitCircle.normalized * 0.4f;
            d.Root.angularVelocity = new Vector3(tip.x, 0f, tip.y);

            all.Add(d);
            ArmUtilities.StandIns[d.Actor] = d.Rig;
            Vector3 tc; float tr, th, hr; Vector3 hc;
            ArmUtilities.Torso(skin, out tc, out tr, out th);
            bool head = ArmUtilities.HeadShape(d.Rig, out hc, out hr);
            LogManager.Info("dummy " + d.Actor + " spawned at " + d.Body.transform.position.ToString("F2") + ", torso " + tc.ToString("F2") + " r " + tr.ToString("F2") + " h " + th.ToString("F2")
                + (head ? ", head " + hc.ToString("F2") + " r " + hr.ToString("F2") : ", no head shape") + ", " + Mass(d).ToString("F0") + " kg");
        }

        // The fur (the body's first material, the one the game colours) in its own colour, without touching shared materials.
        static void Paint(SkinnedMeshRenderer skin, Color c)
        {
            if (skin == null) return;
            var block = new MaterialPropertyBlock();
            skin.GetPropertyBlock(block, 0);
            block.SetColor("_BaseColor", c);
            block.SetColor("_Color", c);
            skin.SetPropertyBlock(block, 0);
        }

        static Part PartOf(Dummy d, Rigidbody b)
        {
            if (b == d.Head) return Part.Head;
            for (int i = 0; i < 2; i++)
            {
                if (d.Arms[i] == null) continue;
                if (b == d.Arms[i].UpperBody) return BodyState.Arm(i == 0);
                if (b == d.Arms[i].ForeBody) return BodyState.Forearm(i == 0);
            }
            return Part.Body;
        }

        static float Mass(Dummy d)
        {
            float m = 0f;
            foreach (var b in d.Bodies) if (b != null) m += b.mass;
            return m;
        }

        // Copied under an inactive parent so none of its scripts wake, then every script is deleted.
        static GameObject CopyWithoutScripts(GameObject source)
        {
            var asleep = new GameObject("MonkeRip asleep");
            asleep.SetActive(false);
            GameObject copy = Object.Instantiate(source, asleep.transform);
            // A component another one still requires waits for a later pass: deleting it first logged ~20 Unity errors a spawn,
            // and the game's anti-cheat counts error logs.
            for (int pass = 0, left = 1; pass < 10 && left > 0; pass++)
            {
                left = 0;
                foreach (var c in copy.GetComponentsInChildren<Component>(true))
                {
                    if (c == null || c is Transform || c is Renderer || c is MeshFilter) continue;
                    if (Needed(c)) { left++; continue; }
                    try { Object.DestroyImmediate(c); } catch { }
                }
            }
            foreach (var t in copy.GetComponentsInChildren<Transform>(true))
            {
                if (t == null) continue;   // under a stump deleted earlier in this loop
                t.gameObject.layer = 0;   // the local body's own layers are partly hidden from the main camera
                if (t.name == "MonkeRip stump" || t.name == "MonkeRip flesh" || t.name == "MonkeRip wound") Object.DestroyImmediate(t.gameObject);
            }
            copy.transform.SetParent(null, true);
            Object.Destroy(asleep);
            return copy;
        }

        static bool Needed(Component c)
        {
            foreach (var other in c.GetComponents<Component>())
            {
                if (other == null || other == c) continue;
                foreach (RequireComponent r in other.GetType().GetCustomAttributes(typeof(RequireComponent), true))
                    if (IsA(c, r.m_Type0) || IsA(c, r.m_Type1) || IsA(c, r.m_Type2)) return true;
            }
            return false;
        }

        static bool IsA(Component c, System.Type t) => t != null && t.IsInstanceOfType(c);

        // The clearest of 8 directions around your head, so it does not start inside a wall; then stood on the floor below.
        static void Place(Transform body, Transform myBody, SkinnedMeshRenderer skin, int walk)
        {
            Transform head = GTPlayer.Instance.headCollider.transform;
            Vector3 forward = Vector3.ProjectOnPlane(head.forward, Vector3.up).normalized;
            Vector3 best = forward;
            float bestClear = -1f;
            for (int i = 0; i < 8; i++)
            {
                Vector3 dir = Quaternion.AngleAxis(i * 45f, Vector3.up) * forward;
                RaycastHit hit;
                float clear = Physics.SphereCast(head.position, 0.3f, dir, out hit, 3f, walk, QueryTriggerInteraction.Ignore) ? hit.distance : 3f;
                if (clear > bestClear + 0.05f) { bestClear = clear; best = dir; }
            }
            float distance = Mathf.Clamp(bestClear - 0.4f, 0.5f, 1.2f);
            float turn = Vector3.SignedAngle(Vector3.ProjectOnPlane(myBody.forward, Vector3.up), -best, Vector3.up);
            // Upright: your own body leans with your head, the dummy does not.
            Quaternion yaw = Quaternion.AngleAxis(turn, Vector3.up) * Quaternion.FromToRotation(myBody.up, Vector3.up) * myBody.rotation;
            body.SetPositionAndRotation(myBody.position + best * distance, yaw);
            if (skin == null) return;
            Vector3 c; float r, h;
            ArmUtilities.Torso(skin, out c, out r, out h);
            RaycastHit floor;
            if (Physics.Raycast(c + Vector3.up * 0.3f, Vector3.down, out floor, 6f, walk, QueryTriggerInteraction.Ignore))
                body.position += Vector3.up * (floor.point.y - (c.y - h * 0.5f) + 0.01f);
        }

        static Collider AddTorso(Dummy d, SkinnedMeshRenderer skin, int walk)
        {
            Transform t = d.Body.transform;
            Vector3 center; float radius, height;
            ArmUtilities.Torso(skin, out center, out radius, out height);
            float k = Mathf.Max(0.001f, t.lossyScale.x);
            var cap = d.Body.AddComponent<CapsuleCollider>();
            cap.center = t.InverseTransformPoint(center);
            cap.radius = radius / k;
            cap.height = height / k;
            Ground.Setup(cap, walk);
            var body = d.Body.AddComponent<Rigidbody>();
            body.mass = Settings.DummyTorsoMass;
            body.angularDamping = 0.5f;
            body.interpolation = RigidbodyInterpolation.Interpolate;
            body.collisionDetectionMode = CollisionDetectionMode.ContinuousDynamic;
            body.maxDepenetrationVelocity = 1f;
            d.Body.layer = Layers.Debris;
            d.Root = body;
            d.Bodies.Add(body);
            return cap;
        }

        // Bones from the body mesh's own list: the copy also holds spare skeletons with the same bone names.
        static Arm AddArm(Dummy d, bool left, Collider torso, int walk)
        {
            var a = new Arm();
            ArmUtilities.ArmBones(d.Rig, left, out a.Upper, out a.Fore, out a.Hand);
            if (a.Upper == null || a.Fore == null || a.Hand == null) { LogManager.Warn("dummy: no arm bones " + (left ? "L" : "R")); return null; }
            a.UpperBody = Segment(d, a.Upper.position, a.Fore.position, walk, torso, Settings.UpperArmRadius, Settings.DummyUpperArmMass);
            a.ForeBody = Segment(d, a.Fore.position, a.Hand.position, walk, null, Settings.ForearmRadius, Settings.DummyForearmMass);   // meets the body once apart
            float upperLength = Vector3.Distance(a.Upper.position, a.Fore.position), foreLength = Vector3.Distance(a.Fore.position, a.Hand.position);
            Joint(d, a.UpperBody, d.Root, a.Upper.position, 80f, 30f, Settings.DummyUpperArmMass + Settings.DummyForearmMass, upperLength);
            Joint(d, a.ForeBody, a.UpperBody, a.Fore.position, 60f, 30f, Settings.DummyForearmMass, foreLength * 0.5f);
            Physics.IgnoreCollision(a.UpperBody.GetComponent<Collider>(), a.ForeBody.GetComponent<Collider>(), true);
            a.UpperOff = Quaternion.Inverse(a.UpperBody.rotation) * a.Upper.rotation;
            a.ForeOff = Quaternion.Inverse(a.ForeBody.rotation) * a.Fore.rotation;
            a.HandOff = Quaternion.Inverse(a.ForeBody.rotation) * a.Hand.rotation;
            a.HandAt = a.ForeBody.transform.InverseTransformPoint(a.Hand.position);
            return a;
        }

        // A ball from the mesh's own head on a loose neck (GILLA); the legs are part of the body mesh, so they go with the torso.
        static void AddHead(Dummy d, Collider torso, int walk)
        {
            Transform bone = ArmUtilities.HeadBone(d.Rig);
            Vector3 center; float radius;
            if (bone == null || !ArmUtilities.HeadShape(d.Rig, out center, out radius)) { LogManager.Warn("dummy: no head"); return; }
            var go = new GameObject("MonkeRip dummy head") { layer = Layers.Debris };
            go.transform.SetPositionAndRotation(center, bone.rotation);
            var ball = go.AddComponent<SphereCollider>();
            ball.radius = radius;
            Ground.Setup(ball, walk);
            Physics.IgnoreCollision(ball, torso, true);
            foreach (var a in d.Arms) if (a != null) Physics.IgnoreCollision(ball, a.UpperBody.GetComponent<Collider>(), true);
            var r = go.AddComponent<Rigidbody>();
            r.mass = Settings.DummyHeadMass;
            r.angularDamping = 2f;
            r.interpolation = RigidbodyInterpolation.Interpolate;
            r.maxDepenetrationVelocity = 1f;
            Vector3 neck = ArmUtilities.Neck(d.Rig);
            Joint(d, r, d.Root, neck, Settings.NeckSwing, Settings.NeckTwist, Settings.DummyHeadMass, radius);
            d.NeckOnBody = d.Root.transform.InverseTransformPoint(neck);
            d.NeckOnHead = go.transform.InverseTransformPoint(neck);
            d.Head = r;
            d.HeadBone = bone;
            d.HeadOff = Quaternion.Inverse(r.rotation) * bone.rotation;
            d.HeadAt = go.transform.InverseTransformPoint(bone.position);
            d.Parts.Add(go);
            d.Bodies.Add(r);
        }

        // Ends at the joints (a longer capsule reached past the hand and sat in the floor, which bounced the arms).
        static Rigidbody Segment(Dummy d, Vector3 from, Vector3 to, int walk, Collider torso, float radius, float mass)
        {
            var go = new GameObject("MonkeRip dummy arm") { layer = Layers.Debris };
            Vector3 axis = to - from;
            go.transform.SetPositionAndRotation((from + to) * 0.5f, Quaternion.FromToRotation(Vector3.up, axis.sqrMagnitude > 1e-6f ? axis.normalized : Vector3.down));
            var c = go.AddComponent<CapsuleCollider>();
            c.radius = radius;
            c.height = Mathf.Max(2f * radius, axis.magnitude);
            Ground.Setup(c, walk);
            if (torso != null) Physics.IgnoreCollision(c, torso, true);   // starts inside it at the shoulder
            var r = go.AddComponent<Rigidbody>();
            r.mass = mass;
            r.angularDamping = Settings.DummyArmDamping;
            r.interpolation = RigidbodyInterpolation.Interpolate;
            r.maxDepenetrationVelocity = 1f;
            d.Parts.Add(go);
            d.Bodies.Add(r);
            return r;
        }

        // The character joint's limits (twist round its x axis, the same swing both ways) on a joint that can be driven, so it
        // can hold a pose. hung/lever: the weight that hangs off it and how far out, which sizes the drive.
        static void Joint(Dummy d, Rigidbody child, Rigidbody parent, Vector3 at, float swing, float twist, float hung, float lever)
        {
            var j = child.gameObject.AddComponent<ConfigurableJoint>();
            j.connectedBody = parent;
            j.anchor = child.transform.InverseTransformPoint(at);
            j.xMotion = j.yMotion = j.zMotion = ConfigurableJointMotion.Locked;
            j.angularXMotion = j.angularYMotion = j.angularZMotion = ConfigurableJointMotion.Limited;
            j.lowAngularXLimit = new SoftJointLimit { limit = -twist };
            j.highAngularXLimit = new SoftJointLimit { limit = twist };
            j.angularYLimit = new SoftJointLimit { limit = swing };
            j.angularZLimit = new SoftJointLimit { limit = swing };
            j.projectionMode = JointProjectionMode.PositionAndRotation;
            j.rotationDriveMode = RotationDriveMode.Slerp;
            float inertia = hung * lever * lever, w = Settings.PoseRate;
            d.Poses.Add(new PoseJoint
            {
                Joint = j, Body = child, Parent = parent, Start = Quaternion.Inverse(parent.rotation) * child.rotation,
                Spring = inertia * w * w, Damper = 2f * inertia * w * Settings.PoseDamping
            });
        }

        // Posing. Held: the joints' targets follow the pose, so limbs move freely. Let go gently: each joint holds
        // the angle it was left at against gravity. Thrown, hit or landing hard: limp until it lies still, then that pose holds.
        public static void FixedTick()
        {
            float now = Time.time;
            foreach (var d in all)
            {
                // The whole body's speed before this step's contacts, for judging a landing (Blows.Landing).
                Vector3 momentum = Vector3.zero;
                float mass = 0f;
                foreach (var b in d.Bodies) if (b != null) { momentum += b.linearVelocity * b.mass; mass += b.mass; }
                d.Velocity = mass > 0f ? momentum / mass : Vector3.zero;

                bool held = false;
                foreach (var b in d.Bodies) if (HandHold.Holds(b)) { held = true; break; }
                if (held) { Follow(d); if (d.Limp) Drive(d, true); }
                else if (d.WasHeld)
                {
                    if (Fastest(d, false) > Settings.PoseLooseSpeed) Loosen(d);
                    else Follow(d);
                }
                else if (d.Limp && Still(d, now)) { Follow(d); Drive(d, true); LogManager.Info("dummy " + d.Actor + " lies still, holds that pose"); }
                d.WasHeld = held;
            }
        }

        // A blow, a throw or a hard landing: the pose gives way.
        public static void Loosen(int actor) { Dummy d = Get(actor); if (d != null) Loosen(d); }

        static void Loosen(Dummy d)
        {
            if (!d.Limp) LogManager.Info("dummy " + d.Actor + " goes limp");
            d.StillSince = -1f;
            Drive(d, false);
        }

        // The joints aim at the pose they are in now.
        static void Follow(Dummy d)
        {
            foreach (var p in d.Poses)
                if (p.Joint != null && p.Body != null && p.Parent != null)
                    p.Joint.targetRotation = Quaternion.Inverse(Quaternion.Inverse(p.Parent.rotation) * p.Body.rotation) * p.Start;
        }

        static void Drive(Dummy d, bool on)
        {
            d.Limp = !on;
            foreach (var p in d.Poses)
                if (p.Joint != null)
                    p.Joint.slerpDrive = on ? new JointDrive { positionSpring = p.Spring, positionDamper = p.Damper, maximumForce = p.Spring * Settings.PoseMaxAngle * Mathf.Deg2Rad } : default(JointDrive);
        }

        static float Fastest(Dummy d, bool spin)
        {
            float top = 0f;
            foreach (var b in d.Bodies) if (b != null) top = Mathf.Max(top, spin ? b.angularVelocity.magnitude : b.linearVelocity.magnitude);
            return top;
        }

        static bool Still(Dummy d, float now)
        {
            if (Fastest(d, false) > Settings.PoseStillSpeed || Fastest(d, true) > Settings.PoseStillSpin) { d.StillSince = -1f; return false; }
            if (d.StillSince < 0f) d.StillSince = now;
            return now - d.StillSince >= Settings.PoseStillSeconds;
        }

        static Dummy Get(int actor)
        {
            foreach (var d in all) if (d.Actor == actor) return d;
            return null;
        }

        static void Remove(Dummy d)
        {
            ArmUtilities.StandIns.Remove(d.Actor);
            foreach (var p in d.Parts) if (p != null) Object.Destroy(p);
            if (d.Body != null) Object.Destroy(d.Body);
            all.Remove(d);
        }

        // The menu's Clear: every dummy, every torn piece and every wound go (nothing disappears by itself).
        public static void Clear()
        {
            HandHold.Release(true);
            HandHold.Release(false);
            LogManager.Info("cleared " + all.Count + " dummies and " + Pieces.Count + " pieces");
            while (all.Count > 0) Remove(all[0]);
            Pieces.ClearPieces();
            Wounds.ClearAll();
            Blood.Stop();
        }
    }
}

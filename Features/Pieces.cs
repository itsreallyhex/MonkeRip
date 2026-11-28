using System.Collections.Generic;
using UnityEngine;

namespace MonkeRip
{
    // Body parts that come off: a snapshot of that monkey's own mesh, split, capped red, with physics. A torn arm is limp
    // (linked bodies the mesh stays skinned to); a torso half is one body.
    // Every modded game makes its own from the state change, so nothing extra is sent.
    public static class Pieces
    {
        const int Gone = MeshSplit.Gone, ArmL = 0, ArmR = 1, TorsoUpper = 2, TorsoLower = 3, ForeL = 4, ForeR = 5, HeadG = 6;
        const float CutKeepSeconds = 3f;   // a cut waits this long for the state change it belongs to
        static readonly Color Flesh = new Color(0.3f, 0.0f, 0.01f);
        static readonly GameObject[] None = new GameObject[0];

        sealed class Cut { public Vector3 At, Axis; public float Time; }

        static Material capMaterial;
        static readonly Dictionary<VRRig, Cut> cuts = new Dictionary<VRRig, Cut>();
        static readonly Queue<GameObject> alive = new Queue<GameObject>();
        static readonly Dictionary<VRRig, List<Renderer>> hiddenBodies = new Dictionary<VRRig, List<Renderer>>();

        public static Material FleshMaterial => Looks.Flesh ?? Cap;

        static Material Cap
        {
            get
            {
                if (capMaterial != null) return capMaterial;
                capMaterial = new Material(Shader.Find("Universal Render Pipeline/Lit"));
                capMaterial.SetColor("_BaseColor", Flesh);   // URP Lit ignores material.color
                capMaterial.SetFloat("_Smoothness", 0.35f);  // a little wet; higher reads pink under the game's warm light
                return capMaterial;
            }
        }

        static int Walk => GorillaLocomotion.GTPlayer.hasInstance ? GorillaLocomotion.GTPlayer.Instance.locomotionEnabledLayers.value : 1;

        // Where the next body tear of this rig happens (world): between the hands, and the hand-to-hand axis.
        public static void CutAt(VRRig rig, Vector3 at, Vector3 axis)
        {
            if (rig != null) cuts[rig] = new Cut { At = at, Axis = axis, Time = Time.time };
        }

        // Returns the bodies made (a torn arm's links, or the torso halves), each with a Rigidbody and a Collider.
        public static GameObject[] Spawn(VRRig rig, Part part)
        {
            SkinnedMeshRenderer skin = rig.mainSkin;
            Mesh source = skin != null ? skin.sharedMesh : null;
            if (source == null || !source.isReadable) { LogManager.Warn("no readable body mesh on " + rig.name); return None; }

            // Baked whole: a part already gone bakes squashed to a point, and the triangles joining it to the rest showed as a
            // crown of spikes on halves. Its triangles are left out instead (Groups) and the hole is capped.
            var baked = new Mesh();
            ArmUtilities.ShowHidden(true);
            skin.BakeMesh(baked, true);
            ArmUtilities.ShowHidden(false);
            Vector3[] positions = baked.vertices;
            Vector3[] normals = baked.normals;
            Vector2[] uv = source.uv;
            BoneWeight[] weights = source.boneWeights;
            var submeshes = new int[source.subMeshCount][];
            for (int s = 0; s < submeshes.Length; s++) submeshes[s] = source.GetTriangles(s);
            Object.Destroy(baked);
            bool[] cuttable; Vector3 cutPoint, cutNormal;
            int[] group = Groups(skin, source, positions, rig, part, out cuttable, out cutPoint, out cutNormal);
            if (cuttable != null) MeshSplit.Clip(ref positions, ref normals, ref uv, ref weights, ref group, submeshes, cuttable, cutPoint, cutNormal);

            // Only the body's own motion: nothing is thrown.
            Vector3 velocity = Vector3.ClampMagnitude(rig.isOfflineVRRig && GorillaLocomotion.GTPlayer.hasInstance ? GorillaLocomotion.GTPlayer.Instance.RigidbodyVelocity : Vector3.zero, Settings.MaxPieceSpeed);
            float k = ArmUtilities.Scale(rig);
            Color fur = Looks.FurOf(skin);
            if (part == Part.Body)
            {
                float half = Settings.BodyMass * Settings.HalfMass;
                var halves = new List<GameObject>();
                foreach (int g in new[] { TorsoUpper, TorsoLower })
                {
                    GameObject p = MakeHalf(rig, group, g, submeshes, positions, normals, uv, weights, skin.bones, velocity, half, fur);
                    if (p != null) halves.Add(p);
                }
                return halves.ToArray();
            }
            // A head is one stiff body with a box a bit smaller than it (GILLA), torn open where the neck was.
            if (part == Part.Head)
            {
                GameObject head = Make(rig, MeshSplit.Build(positions, submeshes, group, HeadG, true), positions, normals, uv, velocity,
                    Settings.BodyMass * Settings.HeadMass, Settings.HeadBox, false);
                if (head == null) return None;
                Wounds.Carry(ArmUtilities.ActorOf(rig), w => w == Part.Head, head, new[] { head.GetComponent<Rigidbody>() });
                return new[] { head };
            }

            // A torn arm: limp, and closed in the model, so it needs no cap.
            bool left = BodyState.IsLeft(part), fore = BodyState.IsForearm(part);
            int which = fore ? (left ? ForeL : ForeR) : (left ? ArmL : ArmR);
            SplitPiece piece = MeshSplit.Build(positions, submeshes, group, which, true);
            if (piece.Empty) return None;
            GameObject[] links = MakeLimp(rig, part, piece, positions, normals, uv, weights, skin.bones, velocity,
                Settings.BodyMass * (fore ? Settings.ForearmMass : Settings.ArmMass), fur);
            return links;
        }

        static void Fur(Renderer r, int submesh, Color fur)
        {
            var block = new MaterialPropertyBlock();
            r.GetPropertyBlock(block, submesh);
            block.SetColor("_FurColor", new Color(fur.r * 0.72f, fur.g * 0.72f, fur.b * 0.72f, 1f));   // the fur's own texture darkens its colour about this much: the rim read lighter
            r.SetPropertyBlock(block, submesh);
        }

        // Arms by their dominant bone (shoulder and upper arm, or forearm, hand and fingers); the torso is one bone, so it is cut by a
        // plane (given for a body tear, with which vertices it cuts: the torso's and head's, not the arms').
        static int[] Groups(SkinnedMeshRenderer skin, Mesh source, Vector3[] positions, VRRig rig, Part part, out bool[] cuttable, out Vector3 point, out Vector3 normal)
        {
            cuttable = null;
            point = normal = Vector3.zero;
            BoneWeight[] weights = source.boneWeights;
            Transform[] bones = skin.bones;
            var group = new int[positions.Length];
            // Baked vertices sit in the renderer's position and turn, at world size.
            Quaternion toLocal = Quaternion.Inverse(skin.transform.rotation);
            Vector3 origin = skin.transform.position, up = (toLocal * rig.transform.up).normalized;
            bool wholeArms = !BodyState.IsForearm(part);
            float low = float.MaxValue, high = float.MinValue;
            var gone = new bool[bones.Length];
            for (int b = 0; b < bones.Length; b++) gone[b] = ArmUtilities.Gone(bones[b]);
            for (int i = 0; i < group.Length; i++)
            {
                int heaviest = ArmUtilities.Heaviest(weights[i]);
                if (heaviest >= 0 && heaviest < gone.Length && gone[heaviest]) { group[i] = Gone; continue; }
                string name = BoneName(bones, heaviest);
                if (part == Part.Head && name == "head_new") { group[i] = HeadG; continue; }
                bool upper = wholeArms || name.StartsWith("shoulder") || name.StartsWith("upper_arm");
                group[i] = name.Contains(".L") ? (upper ? ArmL : ForeL) : name.Contains(".R") ? (upper ? ArmR : ForeR) : TorsoUpper;
                if (group[i] != TorsoUpper) continue;
                float h = Vector3.Dot(positions[i], up);
                if (h < low) low = h;
                if (h > high) high = h;
            }
            if (part != Part.Body) return group;

            Cut c;
            bool given = cuts.TryGetValue(rig, out c) && Time.time - c.Time < CutKeepSeconds;
            cuts.Remove(rig);
            Cuts.Plane(given ? toLocal * (c.At - origin) : up * (low + (high - low) * 0.45f), given ? toLocal * c.Axis : Vector3.zero, up, low, high, out point, out normal);
            // Arms still on stay with the half the middle of their upper arm is on: the shoulder bones sit 3 cm apart by the
            // spine, so a left/right cut put both arms on one half.
            bool leftUp = Cuts.Above(toLocal * (UpperArmMiddle(rig, true) - origin), point, normal);
            bool rightUp = Cuts.Above(toLocal * (UpperArmMiddle(rig, false) - origin), point, normal);
            cuttable = new bool[group.Length];
            for (int i = 0; i < group.Length; i++)
            {
                if (group[i] == Gone) continue;
                cuttable[i] = group[i] != ArmL && group[i] != ArmR;
                bool above = group[i] == ArmL ? leftUp : group[i] == ArmR ? rightUp : Cuts.Above(positions[i], point, normal);
                group[i] = above ? TorsoUpper : TorsoLower;
            }
            return group;
        }

        static Vector3 UpperArmMiddle(VRRig rig, bool left)
        {
            Transform upper, fore, hand;
            ArmUtilities.ArmBones(rig, left, out upper, out fore, out hand);
            return upper != null && fore != null ? (upper.position + fore.position) * 0.5f : ArmUtilities.Shoulder(rig, left);
        }

        static string BoneName(Transform[] bones, int i) => i >= 0 && i < bones.Length && bones[i] != null ? bones[i].name : "";

        // The piece's mesh in the renderer's space: its triangles on the body's materials, the cut caps on the flesh material.
        static Mesh BuildMesh(SkinnedMeshRenderer skin, SplitPiece piece, Vector3[] positions, Vector3[] normals, Vector2[] uv, out Material[] materials)
        {
            int n = piece.Vertices.Length, total = n + piece.CapVertices.Length;
            var v = new Vector3[total];
            var nr = new Vector3[total];
            var u = new Vector2[total];
            for (int i = 0; i < n; i++)
            {
                int src = piece.Vertices[i];
                v[i] = positions[src];
                nr[i] = src < normals.Length ? normals[src] : Vector3.up;
                u[i] = src < uv.Length ? uv[src] : Vector2.zero;
            }
            // The caps' look and noise spot ride in channels the fur does not read (left at zero for the fur, as before).
            var look = new List<Vector2>(new Vector2[total]);
            var spot = new List<Vector3>(new Vector3[total]);
            for (int i = 0; i < piece.CapVertices.Length; i++)
            {
                v[n + i] = piece.CapVertices[i];
                nr[n + i] = piece.CapNormals[i];
                look[n + i] = piece.CapFlesh[i];
                spot[n + i] = piece.CapVertices[i];
            }
            var capTris = new int[piece.CapTriangles.Length];
            for (int i = 0; i < capTris.Length; i++) capTris[i] = piece.CapTriangles[i] + n;

            var mesh = new Mesh { name = "MonkeRip piece" };
            if (total > 65000) mesh.indexFormat = UnityEngine.Rendering.IndexFormat.UInt32;
            mesh.vertices = v; mesh.normals = nr; mesh.uv = u;
            mesh.SetUVs(1, look);
            mesh.SetUVs(2, spot);
            mesh.subMeshCount = piece.Triangles.Length + 1;
            for (int s = 0; s < piece.Triangles.Length; s++) mesh.SetTriangles(piece.Triangles[s], s);
            mesh.SetTriangles(capTris, piece.Triangles.Length);
            mesh.RecalculateBounds();

            materials = new Material[mesh.subMeshCount];
            Material[] skinMats = skin.sharedMaterials;
            for (int s = 0; s < piece.Triangles.Length; s++) materials[s] = skinMats.Length > 0 ? skinMats[Mathf.Min(s, skinMats.Length - 1)] : Cap;
            materials[materials.Length - 1] = FleshMaterial;
            return mesh;
        }

        // A torso half or a head: one rigid body. A half lies down once it lands free.
        static GameObject Make(VRRig rig, SplitPiece piece, Vector3[] positions, Vector3[] normals, Vector2[] uv, Vector3 velocity, float mass, float boxSize, bool liesDown)
        {
            if (piece.Empty) return null;
            SkinnedMeshRenderer skin = rig.mainSkin;
            Material[] materials;
            Mesh mesh = BuildMesh(skin, piece, positions, normals, uv, out materials);

            var go = new GameObject("MonkeRip piece") { layer = Layers.Debris };
            go.transform.SetPositionAndRotation(skin.transform.position, skin.transform.rotation);
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            var look = go.AddComponent<MeshRenderer>();
            look.sharedMaterials = materials;
            Tint(skin, look);
            Fur(look, materials.Length - 1, Looks.FurOf(skin));
            Stains.Share(rig, go, mesh);

            var box = go.AddComponent<BoxCollider>();
            box.center = mesh.bounds.center;
            box.size = Vector3.Max(mesh.bounds.size * boxSize, Vector3.one * 0.04f);
            Ground.Setup(box, Walk);

            var body = go.AddComponent<Rigidbody>();
            body.mass = mass;
            body.interpolation = RigidbodyInterpolation.Interpolate;
            body.collisionDetectionMode = CollisionDetectionMode.ContinuousDynamic;
            body.maxAngularVelocity = Settings.MaxSpin;
            body.solverIterations = Settings.SolverIterations;
            body.linearVelocity = velocity;

            Keep(go, mesh, new[] { body }, null);
            Ground.Arrive(new Collider[] { box });
            PieceLife life = go.GetComponent<PieceLife>();
            Quaternion toLocal = Quaternion.Inverse(go.transform.rotation);
            if (liesDown) life.LiesDown(toLocal * rig.transform.up, toLocal * rig.transform.forward);
            life.FallFlat(velocity);
            LogManager.Info("piece: " + piece.Vertices.Length + " vertices, " + piece.CapTriangles.Length / 6 + " cut edges, at " + go.transform.TransformPoint(mesh.bounds.center).ToString("F2"));
            return go;
        }

        // A torn arm: one body per segment (upper arm, forearm, hand; a forearm piece starts at the elbow), joined at the elbow
        // by a one-way hinge and at the wrist loosely, and the arm's mesh skinned to them so it flops (GILLA's limp arm).
        static GameObject[] MakeLimp(VRRig rig, Part part, SplitPiece piece, Vector3[] positions, Vector3[] normals, Vector2[] uv,
            BoneWeight[] weights, Transform[] bones, Vector3 velocity, float mass, Color fur)
        {
            bool whole = !BodyState.IsForearm(part);
            float bent;
            Rigidbody[] links = ArmLinks(rig, BodyState.IsLeft(part), whole, mass, out bent);
            if (links == null) return null;
            int count = links.Length;
            var linkOfBone = new int[bones.Length];
            for (int b = 0; b < bones.Length; b++) linkOfBone[b] = Mathf.Min(count - 1, Limp.LinkOf(bones[b] != null ? bones[b].name : "", whole));
            GameObject root = SkinTo(rig, piece, positions, normals, uv, weights, linkOfBone, links, fur);
            foreach (var l in links) l.linearVelocity = velocity;
            Keep(root, root.GetComponent<MeshFilter>().sharedMesh, links, links);
            Ground.Arrive(CollidersOf(links));
            bool leftArm = BodyState.IsLeft(part);
            Wounds.Carry(ArmUtilities.ActorOf(rig), w => BodyState.IsArm(w) && BodyState.IsLeft(w) == leftArm && (whole || BodyState.IsForearm(w)), root, links);
            LogManager.Info("limp " + part + " piece: " + count + " links (" + links[0].mass.ToString("F2") + " kg first), elbow bent " + bent.ToString("F0")
                + " degrees, " + piece.Vertices.Length + " vertices");
            var result = new GameObject[count];
            for (int l = 0; l < count; l++) result[l] = links[l].gameObject;
            return result;
        }

        // A torso half: the torso one body (a box round its own vertices), each arm still on it limp like a torn one swinging at the
        // shoulder (a half with stiff arms stood on its arm), and the head on a loose neck (GILLA). Each is its own
        // mesh, so an arm or the head can still be torn off the half (TearLimb).
        static GameObject MakeHalf(VRRig rig, int[] group, int wanted, int[][] submeshes, Vector3[] positions, Vector3[] normals, Vector2[] uv,
            BoneWeight[] weights, Transform[] bones, Vector3 velocity, float mass, Color fur)
        {
            const int Torso = 0, Head = 1, LeftArm = 2, RightArm = 3;
            // An arm or the head already torn off is still in the mesh, collapsed onto its joint: no links for it (they would be built
            // at the collapsed spot); its vertices ride the torso and stay invisible.
            Transform headBone = ArmUtilities.HeadBone(rig);
            bool headShown = headBone != null && headBone.lossyScale.x > 0.01f;
            var armShown = new bool[2];
            for (int s = 0; s < 2; s++)
            {
                Transform shoulderBone = ArmUtilities.ShoulderBone(rig, s == 0), foreBone = ArmUtilities.ForearmBone(rig, s == 0);
                armShown[s] = !((shoulderBone != null && shoulderBone.lossyScale.x < 0.01f) || (foreBone != null && foreBone.lossyScale.x < 0.01f));
            }
            var sub = new int[group.Length];
            var on = new bool[4];
            var torso = new Bounds();
            bool any = false;
            Vector3 headSum = Vector3.zero;
            int headHere = 0, headAll = 0;
            for (int i = 0; i < group.Length; i++)
            {
                string n = BoneName(bones, ArmUtilities.Heaviest(weights[i]));
                bool isHead = n.StartsWith("head");
                if (isHead) headAll++;
                if (group[i] != wanted) { sub[i] = group[i] == Gone ? Gone : -1; continue; }
                int s = Torso;
                if (OnArm(n)) { if (armShown[n.Contains(".L") ? 0 : 1]) s = n.Contains(".L") ? LeftArm : RightArm; }
                else if (isHead && headShown) { s = Head; headSum += positions[i]; headHere++; }
                sub[i] = s;
                on[s] = true;
                if (s != Torso) continue;
                if (!any) { torso = new Bounds(positions[i], Vector3.zero); any = true; } else torso.Encapsulate(positions[i]);
            }
            if (!any) return null;
            if (headHere < 8) { on[Head] = false; for (int i = 0; i < sub.Length; i++) if (sub[i] == Head) sub[i] = Torso; }

            SkinnedMeshRenderer skin = rig.mainSkin;
            float k = ArmUtilities.Scale(rig);
            var half = new GameObject("MonkeRip piece half") { layer = Layers.Debris };
            half.transform.SetPositionAndRotation(skin.transform.position, skin.transform.rotation);   // baked vertices sit in this space
            var box = half.AddComponent<BoxCollider>();
            box.center = torso.center;
            box.size = Vector3.Max(torso.size * 0.85f, Vector3.one * 0.04f);
            Ground.Setup(box, Walk);
            float armMass = Settings.DummyUpperArmMass + Settings.DummyForearmMass;   // kept within 10:1 of the torso, as on dummies
            float headMass = on[Head] ? Mathf.Max(0.5f, Settings.DummyHeadMass * headHere / Mathf.Max(1f, headAll)) : 0f;
            int armCount = (on[LeftArm] ? 1 : 0) + (on[RightArm] ? 1 : 0);
            var body = half.AddComponent<Rigidbody>();
            body.mass = Mathf.Max(5f, mass - armMass * armCount - headMass);
            body.interpolation = RigidbodyInterpolation.Interpolate;
            body.collisionDetectionMode = CollisionDetectionMode.ContinuousDynamic;
            body.maxAngularVelocity = Settings.MaxSpin;
            body.solverIterations = Settings.SolverIterations;
            body.solverVelocityIterations = Settings.SolverVelocityIterations;

            SplitPiece torsoPiece = MeshSplit.Build(positions, submeshes, sub, Torso);
            GameObject root = SkinTo(rig, torsoPiece, positions, normals, uv, weights, new int[bones.Length], new[] { body }, fur);
            var all = new List<Rigidbody> { body };
            var limbs = new List<Limb>();
            int actor = ArmUtilities.ActorOf(rig);

            if (on[Head])
            {
                Vector3 centre = headSum / headHere;
                float reach = 0f;
                for (int i = 0; i < sub.Length; i++) if (sub[i] == Head) reach += (positions[i] - centre).magnitude;
                reach /= headHere;
                Rigidbody head = Ball(half.transform.TransformPoint(centre), 0.9f * reach, headMass);
                var neck = head.gameObject.AddComponent<CharacterJoint>();
                neck.connectedBody = body;
                neck.anchor = head.transform.InverseTransformPoint(ArmUtilities.Neck(rig));
                neck.axis = head.transform.InverseTransformDirection(rig.transform.up);
                neck.lowTwistLimit = new SoftJointLimit { limit = -Settings.NeckTwist };
                neck.highTwistLimit = new SoftJointLimit { limit = Settings.NeckTwist };
                neck.swing1Limit = neck.swing2Limit = new SoftJointLimit { limit = Settings.NeckSwing };
                neck.enableProjection = true;
                Physics.IgnoreCollision(head.GetComponent<Collider>(), box, true);
                GameObject headRoot = SkinTo(rig, MeshSplit.Build(positions, submeshes, sub, Head), positions, normals, uv, weights, new int[bones.Length], new[] { head }, fur);
                headRoot.AddComponent<OwnedMesh>().Mesh = headRoot.GetComponent<MeshFilter>().sharedMesh;
                limbs.Add(new Limb { Root = headRoot, Links = new[] { head }, Joint = neck, Head = true, OnTorso = body.transform.InverseTransformPoint(ArmUtilities.Neck(rig)) });
                all.Add(head);
                Wounds.Carry(actor, w => w == Part.Head, headRoot, new[] { head });
            }
            for (int s = 0; s < 2; s++)
            {
                if (!on[LeftArm + s]) continue;
                bool left = s == 0;
                float bent;
                Rigidbody[] arm = ArmLinks(rig, left, true, armMass, out bent);
                if (arm == null) continue;
                Transform upperBone, foreBone, handBone;
                ArmUtilities.ArmBones(rig, left, out upperBone, out foreBone, out handBone);
                var shoulder = arm[0].gameObject.AddComponent<CharacterJoint>();
                shoulder.connectedBody = body;
                shoulder.anchor = arm[0].transform.InverseTransformPoint(upperBone.position);
                shoulder.swing1Limit = shoulder.swing2Limit = new SoftJointLimit { limit = 80f };
                shoulder.lowTwistLimit = new SoftJointLimit { limit = -30f };
                shoulder.highTwistLimit = new SoftJointLimit { limit = 30f };
                shoulder.enableProjection = true;
                foreach (var l in arm) foreach (var o in all) Physics.IgnoreCollision(l.GetComponent<Collider>(), o.GetComponent<Collider>(), true);
                var linkOfBone = new int[bones.Length];
                for (int b = 0; b < bones.Length; b++) linkOfBone[b] = Limp.LinkOf(bones[b] != null ? bones[b].name : "", true);
                GameObject armRoot = SkinTo(rig, MeshSplit.Build(positions, submeshes, sub, LeftArm + s), positions, normals, uv, weights, linkOfBone, arm, fur);
                armRoot.AddComponent<OwnedMesh>().Mesh = armRoot.GetComponent<MeshFilter>().sharedMesh;
                limbs.Add(new Limb { Root = armRoot, Links = arm, Joint = shoulder, Left = left, OnTorso = body.transform.InverseTransformPoint(upperBone.position) });
                all.AddRange(arm);
                Wounds.Carry(actor, w => BodyState.IsArm(w) && BodyState.IsLeft(w) == left, armRoot, arm);
            }
            Wounds.Carry(actor, w => true, root, new[] { body });

            Rigidbody[] links = all.ToArray();
            foreach (var l in links) l.linearVelocity = velocity;
            Keep(root, root.GetComponent<MeshFilter>().sharedMesh, links, new[] { body });
            Ground.Arrive(CollidersOf(links));
            PieceLife life = root.GetComponent<PieceLife>();
            life.Limbs.AddRange(limbs);
            life.Fur = fur;
            life.Scale = k;
            Quaternion toLocal = Quaternion.Inverse(half.transform.rotation);
            life.LiesDown(toLocal * rig.transform.up, toLocal * rig.transform.forward);
            life.FallFlat(velocity);
            LogManager.Info("half: " + torsoPiece.Vertices.Length + " vertices, " + torsoPiece.CapTriangles.Length / 18 + " cut edges, torso " + body.mass.ToString("F0") + " kg, "
                + armCount + " limp arms" + (on[Head] ? ", a loose head (" + headMass.ToString("F1") + " kg)" : "") + ", at " + half.transform.TransformPoint(torso.center).ToString("F2"));
            return half;
        }

        // An arm or head still on a torso half, what holds it there, and where that joint sits on the torso (the torso's space).
        public sealed class Limb { public GameObject Root; public Rigidbody[] Links; public Joint Joint; public bool Head, Left; public Vector3 OnTorso; }

        // The second hand pulling an arm or the head off a half the first hand holds tears it off there (GILLA). The hand on it keeps
        // it: it was holding that very link. Both ends get torn open and bleed.
        public static bool TearLimb(Rigidbody held, out Vector3 at, out Part what)
        {
            at = held != null ? held.position : Vector3.zero;
            what = Part.Left;
            PieceLife half = LifeOf(held);
            Limb limb = half != null ? half.LimbOf(held) : null;
            if (limb == null) return false;
            Rigidbody torso = half.Bodies[0];
            at = limb.Joint != null ? limb.Joint.transform.TransformPoint(limb.Joint.anchor) : limb.Links[0].position;
            what = limb.Head ? Part.Head : BodyState.Arm(limb.Left);
            if (limb.Joint != null) Object.Destroy(limb.Joint);
            half.Limbs.Remove(limb);
            half.Drop(limb.Links);
            var life = limb.Root.AddComponent<PieceLife>();
            life.Init(limb.Root.GetComponent<MeshFilter>().sharedMesh, limb.Links, limb.Links);
            life.Fur = half.Fur;
            life.Scale = half.Scale;
            foreach (var b in limb.Links)
            {
                b.GetComponent<PieceLink>().Life = life;
                b.GetComponent<Impact>().Piece = life;
            }
            alive.Enqueue(limb.Root);
            half.Wake();

            float k = half.Scale;
            Vector3 outOfHalf = (torso.transform.TransformPoint(limb.OnTorso) - torso.worldCenterOfMass).normalized;
            Blood.TornLoose(torso.transform, limb.Links[0].transform, at, outOfHalf, k);
            LogManager.Info("tore the " + (limb.Head ? "head" : (limb.Left ? "left" : "right") + " arm") + " off a half (" + limb.Links.Length + " links, "
                + MassOf(limb.Links[0]).ToString("F1") + " kg)");
            return true;
        }

        // Which hand pulls a limb off a half the other holds by its torso: 0 left, 1 right, -1 neither.
        public static int LimbPull(Rigidbody left, Rigidbody right)
        {
            PieceLife a = LifeOf(left), b = LifeOf(right);
            if (a == null || a != b) return -1;
            if (a.IsTorso(left) && a.LimbOf(right) != null) return 1;
            if (a.IsTorso(right) && a.LimbOf(left) != null) return 0;
            return -1;
        }

        static PieceLife LifeOf(Rigidbody body)
        {
            PieceLink link = body != null ? body.GetComponent<PieceLink>() : null;
            return link != null ? link.Life : null;
        }

        static Rigidbody Ball(Vector3 at, float radius, float mass)
        {
            var go = new GameObject("MonkeRip piece head") { layer = Layers.Debris };
            go.transform.position = at;
            var c = go.AddComponent<SphereCollider>();
            c.radius = Mathf.Max(0.02f, radius);
            Ground.Setup(c, Walk);
            var r = go.AddComponent<Rigidbody>();
            r.mass = mass;
            r.solverIterations = Settings.SolverIterations;
            r.solverVelocityIterations = Settings.SolverVelocityIterations;
            r.linearDamping = 0.05f;
            r.angularDamping = 0.6f;
            r.maxAngularVelocity = Settings.MaxSpin;
            r.maxDepenetrationVelocity = 1f;
            r.interpolation = RigidbodyInterpolation.Interpolate;
            r.collisionDetectionMode = CollisionDetectionMode.ContinuousDynamic;
            return r;
        }

        // An arm bone below the shoulder (the shoulder bones sit by the spine, so they stay with the torso).
        static bool OnArm(string bone) => (bone.Contains(".L") || bone.Contains(".R")) && !bone.StartsWith("shoulder");

        static Collider[] CollidersOf(Rigidbody[] bodies)
        {
            var c = new Collider[bodies.Length];
            for (int i = 0; i < c.Length; i++) c[i] = bodies[i].GetComponent<Collider>();
            return c;
        }

        // An arm's links from its bones now, jointed: the elbow bends one way, the wrist is loose. whole: from the shoulder.
        static Rigidbody[] ArmLinks(VRRig rig, bool left, bool whole, float mass, out float bent)
        {
            bent = 0f;
            Transform upperBone, foreBone, handBone;
            ArmUtilities.ArmBones(rig, left, out upperBone, out foreBone, out handBone);
            if (upperBone == null || foreBone == null || handBone == null) return null;
            float k = ArmUtilities.Scale(rig);
            Vector3 u = upperBone.position, f = foreBone.position, h = handBone.position;
            Vector3 tip = h + (h - f).normalized * (Settings.HandLength * k);
            Vector3[] points = whole ? new[] { u, f, h, tip } : new[] { f, h, tip };
            float[] share = whole ? new[] { Settings.UpperShare, Settings.ForeShare, Settings.HandShare }
                                  : new[] { Settings.ForeShare / (Settings.ForeShare + Settings.HandShare), Settings.HandShare / (Settings.ForeShare + Settings.HandShare) };
            float[] radius = whole ? new[] { Settings.UpperArmRadius, Settings.ForearmRadius, Settings.ForearmRadius * 0.8f }
                                   : new[] { Settings.ForearmRadius, Settings.ForearmRadius * 0.8f };
            int count = points.Length - 1;
            var links = new Rigidbody[count];
            for (int i = 0; i < count; i++) links[i] = Link(points[i], points[i + 1], radius[i] * k, mass * share[i]);
            for (int i = 0; i < count; i++)
                for (int j = i + 1; j < count; j++)
                    Physics.IgnoreCollision(links[i].GetComponent<Collider>(), links[j].GetComponent<Collider>(), true);

            // The elbow bends one way: around the axis it is bent around now, or forward for a nearly straight arm.
            if (whole)
            {
                Vector3 upperDir = f - u, foreDir = h - f, axis = Vector3.Cross(upperDir, foreDir);
                bent = Vector3.Angle(upperDir, foreDir);
                if (bent < 10f || axis.sqrMagnitude < 1e-8f) { axis = Vector3.Cross(upperDir, rig.transform.forward); bent = 0f; }
                if (axis.sqrMagnitude < 1e-8f) axis = rig.transform.right;
                float low, high;
                Limp.ElbowLimits(bent, out low, out high);
                // A CharacterJoint's twist turns the other way round its axis (in game the range came out mirrored), so it gets -axis.
                JoinLinks(links[1], links[0], f, -axis.normalized, low, high, 3f);
                JoinLinks(links[2], links[1], h, (h - f).normalized, -Settings.WristTwist, Settings.WristTwist, Settings.WristSwing);
            }
            else JoinLinks(links[1], links[0], h, (h - f).normalized, -Settings.WristTwist, Settings.WristTwist, Settings.WristSwing);
            return links;
        }

        // The piece's mesh on its own object, moved with the links on the CPU (LimpSkin). Each vertex follows the links its old
        // bones belong to; the caps follow the nearest link.
        static GameObject SkinTo(VRRig rig, SplitPiece piece, Vector3[] positions, Vector3[] normals, Vector2[] uv, BoneWeight[] weights, int[] linkOfBone, Rigidbody[] links, Color fur)
        {
            SkinnedMeshRenderer skin = rig.mainSkin;
            int count = links.Length;
            Material[] materials;
            Mesh mesh = BuildMesh(skin, piece, positions, normals, uv, out materials);
            var root = new GameObject("MonkeRip piece") { layer = Layers.Debris };
            root.transform.SetPositionAndRotation(skin.transform.position, skin.transform.rotation);
            foreach (var l in links) l.transform.SetParent(root.transform, true);

            var skinWeights = new BoneWeight[mesh.vertexCount];
            for (int i = 0; i < piece.Vertices.Length; i++) skinWeights[i] = Merge(weights[piece.Vertices[i]], linkOfBone, count);
            for (int i = piece.Vertices.Length; i < skinWeights.Length; i++)
            {
                Vector3 p = root.transform.TransformPoint(piece.CapVertices[i - piece.Vertices.Length]);
                int best = 0;
                for (int l = 1; l < count; l++)
                    if ((links[l].position - p).sqrMagnitude < (links[best].position - p).sqrMagnitude) best = l;
                skinWeights[i] = new BoneWeight { boneIndex0 = best, weight0 = 1f };
            }
            var binds = new Matrix4x4[count];
            var linkTransforms = new Transform[count];
            for (int l = 0; l < count; l++)
            {
                linkTransforms[l] = links[l].transform;
                binds[l] = links[l].transform.worldToLocalMatrix * root.transform.localToWorldMatrix;
            }
            mesh.boneWeights = skinWeights;   // read by the test tool only
            mesh.MarkDynamic();
            root.AddComponent<MeshFilter>().sharedMesh = mesh;
            var renderer = root.AddComponent<MeshRenderer>();
            renderer.sharedMaterials = materials;
            Tint(skin, renderer);
            Fur(renderer, materials.Length - 1, fur);
            root.AddComponent<LimpSkin>().Init(mesh, linkTransforms, skinWeights, binds);
            Stains.Share(rig, root, mesh);
            return root;
        }

        static Rigidbody Link(Vector3 from, Vector3 to, float radius, float mass)
        {
            var go = new GameObject("MonkeRip piece link") { layer = Layers.Debris };
            Vector3 axis = to - from;
            go.transform.SetPositionAndRotation((from + to) * 0.5f, Quaternion.FromToRotation(Vector3.up, axis.sqrMagnitude > 1e-8f ? axis.normalized : Vector3.down));
            var c = go.AddComponent<CapsuleCollider>();
            c.radius = radius;
            c.height = Mathf.Max(radius * 2f, axis.magnitude + radius);
            Ground.Setup(c, Walk);
            var r = go.AddComponent<Rigidbody>();
            r.mass = Mathf.Max(0.05f, mass);
            r.solverIterations = Settings.SolverIterations;
            r.solverVelocityIterations = Settings.SolverVelocityIterations;
            r.linearDamping = 0.05f;
            r.angularDamping = 0.6f;
            r.maxAngularVelocity = Settings.MaxSpin;
            r.maxDepenetrationVelocity = 1f;
            r.interpolation = RigidbodyInterpolation.Interpolate;
            r.collisionDetectionMode = CollisionDetectionMode.ContinuousDynamic;
            return r;
        }

        // A joint whose twist runs round `axis` from low to high degrees and barely swings (a hinge), or swings `swing` (a wrist).
        static void JoinLinks(Rigidbody child, Rigidbody parent, Vector3 at, Vector3 axis, float low, float high, float swing)
        {
            var j = child.gameObject.AddComponent<CharacterJoint>();
            j.connectedBody = parent;
            j.anchor = child.transform.InverseTransformPoint(at);
            j.axis = child.transform.InverseTransformDirection(axis);
            Vector3 side = Vector3.Cross(axis, child.transform.up);
            j.swingAxis = child.transform.InverseTransformDirection(side.sqrMagnitude > 1e-8f ? side.normalized : child.transform.right);
            j.lowTwistLimit = new SoftJointLimit { limit = low };
            j.highTwistLimit = new SoftJointLimit { limit = high };
            j.swing1Limit = new SoftJointLimit { limit = swing };
            j.swing2Limit = new SoftJointLimit { limit = swing };
            j.enableProjection = true;
        }

        // Reused for every vertex: a tear skins thousands of them in its own frame.
        static float[] mergeSum = new float[8];
        static readonly int[] mergeOrder = new int[3];

        static BoneWeight Merge(BoneWeight w, int[] linkOfBone, int count)
        {
            if (mergeSum.Length < count) mergeSum = new float[count];
            float[] sum = mergeSum;
            System.Array.Clear(sum, 0, count);
            Add(sum, linkOfBone, w.boneIndex0, w.weight0);
            Add(sum, linkOfBone, w.boneIndex1, w.weight1);
            Add(sum, linkOfBone, w.boneIndex2, w.weight2);
            Add(sum, linkOfBone, w.boneIndex3, w.weight3);
            // The three heaviest links, heaviest first, as Unity expects.
            int kept = 0;
            float total = 0f;
            for (int l = 0; l < count; l++)
            {
                if (sum[l] <= 0f) continue;
                int at = kept < 3 ? kept++ : 3;
                while (at > 0 && sum[mergeOrder[at - 1]] < sum[l]) { if (at < 3) mergeOrder[at] = mergeOrder[at - 1]; at--; }
                if (at < 3) mergeOrder[at] = l;
            }
            for (int i = 0; i < kept; i++) total += sum[mergeOrder[i]];
            if (kept == 0 || total <= 0f) return new BoneWeight { boneIndex0 = 0, weight0 = 1f };
            var r = new BoneWeight { boneIndex0 = mergeOrder[0], weight0 = sum[mergeOrder[0]] / total };
            if (kept > 1) { r.boneIndex1 = mergeOrder[1]; r.weight1 = sum[mergeOrder[1]] / total; }
            if (kept > 2) { r.boneIndex2 = mergeOrder[2]; r.weight2 = sum[mergeOrder[2]] / total; }
            return r;
        }

        static void Add(float[] sum, int[] linkOfBone, int bone, float weight)
        {
            if (weight > 0f && bone >= 0 && bone < linkOfBone.Length) sum[linkOfBone[bone]] += weight;
        }

        // A dummy's own colour (a property block on its body) carried onto its pieces.
        public static void Tint(Renderer from, Renderer to)
        {
            if (from == null || !from.HasPropertyBlock()) return;
            var block = new MaterialPropertyBlock();
            for (int i = 0; i < from.sharedMaterials.Length && i < to.sharedMaterials.Length; i++)
            {
                from.GetPropertyBlock(block, i);
                if (!block.isEmpty) to.SetPropertyBlock(block, i);
            }
        }

        static void Keep(GameObject root, Mesh mesh, Rigidbody[] bodies, Rigidbody[] links)
        {
            var life = root.AddComponent<PieceLife>();
            life.Init(mesh, bodies, links);
            foreach (var b in bodies)
            {
                b.gameObject.AddComponent<PieceLink>().Life = life;
                b.gameObject.AddComponent<Impact>().Piece = life;
                b.gameObject.AddComponent<GroundDrag>();
            }
            alive.Enqueue(root);   // kept until Clear all; a settled piece is frozen, so many cost little
        }

        public static int Count { get { int n = 0; foreach (var p in alive) if (p != null) n++; return n; } }

        // Hold Y: every loose piece goes; hidden bodies stay as they are.
        public static void ClearPieces()
        {
            while (alive.Count > 0) { var go = alive.Dequeue(); if (go != null) Object.Destroy(go); }
        }

        // The loose piece nearest to either point within reach (a hand's wrist and palm), and the spot on it.
        public static bool Nearest(Vector3 a, Vector3 b, float reach, out Rigidbody body, out Vector3 at, out bool second)
        {
            body = null; at = a; second = false;
            float best = reach;
            foreach (var root in alive)
            {
                PieceLife life = root != null ? root.GetComponent<PieceLife>() : null;
                if (life == null) continue;
                foreach (var r in life.Bodies)
                {
                    Collider c = r != null ? r.GetComponent<Collider>() : null;
                    if (c == null) continue;
                    for (int i = 0; i < 2; i++)
                    {
                        Vector3 p = i == 0 ? a : b, q = c.ClosestPoint(p);
                        float d = Vector3.Distance(p, q);
                        if (d < best) { best = d; body = r; at = q; second = i == 1; }
                    }
                }
            }
            return body != null;
        }

        // Every body of the piece this body belongs to (itself alone if it is not a piece).
        public static Rigidbody[] BodiesOf(Rigidbody body)
        {
            PieceLink link = body != null ? body.GetComponent<PieceLink>() : null;
            return link != null && link.Life != null ? link.Life.Bodies : new[] { body };
        }

        public static float MassOf(Rigidbody body)
        {
            float m = 0f;
            foreach (var r in BodiesOf(body)) if (r != null) m += r.mass;
            return m;
        }

        // A frozen piece moves again.
        public static void Wake(Rigidbody body)
        {
            PieceLink link = body != null ? body.GetComponent<PieceLink>() : null;
            if (link != null && link.Life != null) link.Life.Wake();
        }

        // Let go: the piece keeps the speed its swing gave it (capped), and never leaves from the far side of a wall.
        public static Vector3 Throw(Rigidbody body, Vector3 hand)
        {
            PieceLink link = body != null ? body.GetComponent<PieceLink>() : null;
            if (link == null || link.Life == null) return Vector3.zero;
            link.Life.Wake();
            RaycastHit hit;
            Vector3 centre = body.worldCenterOfMass, shift = Vector3.zero;
            if (Physics.Linecast(hand, centre, out hit, Walk, QueryTriggerInteraction.Ignore)) shift = hit.point + hit.normal * Settings.WallGap - centre;
            foreach (var r in link.Life.Bodies)
            {
                if (r == null) continue;
                r.position += shift;
                r.linearVelocity = Limp.Throw(r.linearVelocity);
            }
            Vector3 v = body.linearVelocity;
            link.Life.FallFlat(v);
            return v;
        }

        // A halved player's real body is replaced by the pieces on modded screens.
        public static void SetBodyHidden(VRRig rig, bool hide)
        {
            List<Renderer> list;
            bool has = hiddenBodies.TryGetValue(rig, out list);
            if (hide == has) return;
            if (hide)
            {
                list = new List<Renderer>();
                Transform body = rig.mainSkin != null ? rig.mainSkin.transform.parent : rig.transform;   // the body and everything worn on it
                foreach (var r in body.GetComponentsInChildren<Renderer>(false))
                    if (r.enabled) { r.enabled = false; list.Add(r); }
                hiddenBodies[rig] = list;
            }
            else
            {
                foreach (var r in list) if (r != null) r.enabled = true;
                hiddenBodies.Remove(rig);
            }
        }

        public static void Clear()
        {
            cuts.Clear();
            foreach (var kv in hiddenBodies) foreach (var r in kv.Value) if (r != null) r.enabled = true;
            hiddenBodies.Clear();
            while (alive.Count > 0) { var go = alive.Dequeue(); if (go != null) Object.Destroy(go); }
        }
    }

    // Marks a body as part of a piece.
    public sealed class PieceLink : MonoBehaviour { public PieceLife Life; }

    // A torn arm's mesh moved with its links on the CPU, only while they move. A SkinnedMeshRenderer over the links was never
    // re-skinned by the game's loop (its bounds never left the tear spot, even with fixed bounds on a root bone), so the arm
    // stayed drawn where it tore while its links hung from the hand.
    public sealed class LimpSkin : MonoBehaviour
    {
        public Transform[] Links;
        Mesh mesh;
        Vector3[] rest, restNormals, now, nowNormals;
        BoneWeight[] weights;
        Matrix4x4[] binds, m;
        Vector3[] lastPos;
        Quaternion[] lastRot;

        public void Init(Mesh target, Transform[] links, BoneWeight[] w, Matrix4x4[] bindposes)
        {
            mesh = target; Links = links; weights = w; binds = bindposes;
            rest = mesh.vertices; restNormals = mesh.normals;
            now = new Vector3[rest.Length]; nowNormals = new Vector3[rest.Length];
            m = new Matrix4x4[links.Length];
            lastPos = new Vector3[links.Length]; lastRot = new Quaternion[links.Length];
            for (int l = 0; l < links.Length; l++) lastPos[l] = new Vector3(float.NaN, 0f, 0f);
        }

        bool Moved()
        {
            bool moved = false;
            for (int l = 0; l < Links.Length; l++)
            {
                if (Links[l] == null) continue;
                Vector3 p = Links[l].position; Quaternion q = Links[l].rotation;
                if (!((p - lastPos[l]).sqrMagnitude < 1e-8f) || Quaternion.Angle(q, lastRot[l]) > 0.05f) { moved = true; lastPos[l] = p; lastRot[l] = q; }
            }
            return moved;
        }

        // After physics has written this frame's (interpolated) link poses.
        void LateUpdate()
        {
            if (!Moved()) return;
            Matrix4x4 toRoot = transform.worldToLocalMatrix;
            for (int l = 0; l < Links.Length; l++) m[l] = Links[l] != null ? toRoot * Links[l].localToWorldMatrix * binds[l] : Matrix4x4.identity;
            for (int i = 0; i < rest.Length; i++)
            {
                BoneWeight w = weights[i];
                Vector3 v = rest[i], n = restNormals[i];
                Vector3 p = m[w.boneIndex0].MultiplyPoint3x4(v) * w.weight0, d = m[w.boneIndex0].MultiplyVector(n) * w.weight0;
                if (w.weight1 > 0f) { p += m[w.boneIndex1].MultiplyPoint3x4(v) * w.weight1; d += m[w.boneIndex1].MultiplyVector(n) * w.weight1; }
                if (w.weight2 > 0f) { p += m[w.boneIndex2].MultiplyPoint3x4(v) * w.weight2; d += m[w.boneIndex2].MultiplyVector(n) * w.weight2; }
                now[i] = p;
                nowNormals[i] = d;   // the lit shader normalizes
            }
            mesh.vertices = now;
            mesh.normals = nowNormals;
            mesh.RecalculateBounds();
        }
    }

    // A piece's life: frozen once it lies still, woken while held; it stays until you hold Y.
    public sealed class PieceLife : MonoBehaviour
    {
        const float SampleEvery = 0.5f;

        public Rigidbody[] Bodies { get; private set; }
        public readonly List<Pieces.Limb> Limbs = new List<Pieces.Limb>();   // a half's arms and head, still jointed on
        public Color Fur;
        public float Scale = 1f;
        Rigidbody[] links;   // separate objects (a limp arm's segments), destroyed with the piece

        public bool IsTorso(Rigidbody b) => b != null && Limbs.Count > 0 && Bodies.Length > 0 && b == Bodies[0];

        public Pieces.Limb LimbOf(Rigidbody b)
        {
            foreach (var l in Limbs) if (System.Array.IndexOf(l.Links, b) >= 0) return l;
            return null;
        }

        // A limb torn off: no longer this piece's.
        public void Drop(Rigidbody[] gone)
        {
            var kept = new List<Rigidbody>();
            foreach (var b in Bodies) if (System.Array.IndexOf(gone, b) < 0) kept.Add(b);
            Bodies = kept.ToArray();
            positions.Clear();
            turns.Clear();
        }
        Mesh mesh;
        float nextSample, born;
        bool frozen;
        readonly Queue<Vector3[]> positions = new Queue<Vector3[]>();
        readonly Queue<Quaternion[]> turns = new Queue<Quaternion[]>();

        public void Init(Mesh m, Rigidbody[] bodies, Rigidbody[] separate)
        {
            mesh = m;
            Bodies = bodies;
            links = separate;
            born = Time.time;
        }

        // A torso half lies down after it lands free: its long axis, and its facing, in its own space.
        Vector3 along, facing, pushed;
        float flatUntil = -1f;

        public void LiesDown(Vector3 localAlong, Vector3 localFacing) { along = localAlong; facing = localFacing; }

        public void FallFlat(Vector3 push)
        {
            if (along == Vector3.zero) return;
            pushed = push;
            flatUntil = Time.time + Settings.FlatSeconds;
        }

        bool Held()
        {
            foreach (var b in Bodies) if (HandHold.Holds(b)) return true;
            return false;
        }

        void FixedUpdate()
        {
            if (flatUntil < 0f) return;
            Rigidbody b = Bodies[0];
            if (Time.time > flatUntil || b == null || b.isKinematic) { flatUntil = -1f; return; }
            if (Held()) return;
            b.angularVelocity = Limp.FlatSpin(b.rotation * along, pushed, b.rotation * facing);
        }

        public void Wake()
        {
            positions.Clear();
            turns.Clear();
            if (!frozen) return;
            frozen = false;
            foreach (var b in Bodies) if (b != null) b.isKinematic = false;
        }

        void Update()
        {
            float now = Time.time;
            if (Held()) Wake();
            else if (!frozen && now >= nextSample) Sample(now);
        }

        // Still when every part moved less than SettleDistance and turned less than SettleAngle over SettleSeconds.
        void Sample(float now)
        {
            nextSample = now + SampleEvery;
            var p = new Vector3[Bodies.Length];
            var q = new Quaternion[Bodies.Length];
            for (int i = 0; i < Bodies.Length; i++) if (Bodies[i] != null) { p[i] = Bodies[i].position; q[i] = Bodies[i].rotation; }
            positions.Enqueue(p);
            turns.Enqueue(q);
            int span = Mathf.RoundToInt(Settings.SettleSeconds / SampleEvery);
            if (positions.Count <= span) return;
            Vector3[] p0 = positions.Dequeue();
            Quaternion[] q0 = turns.Dequeue();
            for (int i = 0; i < Bodies.Length; i++)
                if (Bodies[i] != null && !Limp.Still(Vector3.Distance(p0[i], p[i]), Quaternion.Angle(q0[i], q[i]))) return;
            frozen = true;
            foreach (var b in Bodies) if (b != null) b.isKinematic = true;
            LogManager.Info("piece settled after " + (now - born).ToString("F1") + " s at " + Bodies[0].position.ToString("F2") + Elbow()
                + (along == Vector3.zero ? "" : ", long axis " + Vector3.Angle(Bodies[0].rotation * along, Vector3.up).ToString("F0") + " degrees from upright"));
        }

        // For checking the elbow only ever bends the natural way.
        string Elbow()
        {
            if (links == null || links.Length < 3 || links[0].GetComponent<BoxCollider>() != null) return "";   // a half's link 1 hangs at the shoulder
            Vector3 upper = links[0].transform.up, fore = links[1].transform.up;
            CharacterJoint j = links[1].GetComponent<CharacterJoint>();
            if (j == null) return "";
            Vector3 axis = -links[1].transform.TransformDirection(j.axis);   // the joint holds -bend axis
            return ", elbow at " + Vector3.SignedAngle(upper, fore, axis).ToString("F0") + " degrees around its bend axis";
        }

        void OnDestroy()
        {
            if (mesh != null) Destroy(mesh);
            if (links != null) foreach (var l in links) if (l != null) Destroy(l.gameObject);
            foreach (var l in Limbs) if (l.Root != null) Destroy(l.Root);
        }
    }

    // A mesh made for one object goes with it.
    public sealed class OwnedMesh : MonoBehaviour
    {
        public Mesh Mesh;
        void OnDestroy() { if (Mesh != null) Destroy(Mesh); }
    }
}

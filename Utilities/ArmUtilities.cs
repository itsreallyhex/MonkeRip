using System.Collections.Generic;
using UnityEngine;

namespace MonkeRip
{
    public static class ArmUtilities
    {
        const float HiddenScale = 0.0001f;

        sealed class Limbs
        {
            public Transform ShoulderL, UpperL, ForeL, HandL, ShoulderR, UpperR, ForeR, HandR, BodyLeaf, UpperLeafL, ForeLeafL, UpperLeafR, ForeLeafR, Head, HeadLeaf;
            public Vector3 HeadCenter; public float HeadRadius;   // in HeadLeaf's space, from the mesh's own head vertices
            public float HeadWorldScale = 1f;                     // HeadLeaf's size while shown
        }

        static readonly Dictionary<VRRig, Limbs> limbs = new Dictionary<VRRig, Limbs>();
        static readonly Dictionary<Transform, Vector3> hidden = new Dictionary<Transform, Vector3>();

        // Stand-in bodies for testing without a second player, by a made-up actor number. Empty in normal play.
        public static readonly Dictionary<int, VRRig> StandIns = new Dictionary<int, VRRig>();

        public static int LocalActor => NetworkSystem.Instance != null ? NetworkSystem.Instance.LocalPlayerID : -1;

        public static VRRig LocalRig => GorillaTagger.hasInstance ? GorillaTagger.Instance.offlineVRRig : null;

        // Not TryGetVrrig: it assigns a rig to a player who has none.
        public static VRRig RigOf(int actor)
        {
            if (actor == LocalActor) return LocalRig;
            VRRig standIn;
            if (StandIns.TryGetValue(actor, out standIn)) return standIn;
            foreach (VRRig rig in VRRigCache.ActiveRigs)
                if (rig != null && !rig.isOfflineVRRig && rig.Creator != null && rig.Creator.ActorNumber == actor)
                    return rig;
            return null;
        }

        public static int ActorOf(VRRig rig) => rig == LocalRig ? LocalActor : rig.Creator != null ? rig.Creator.ActorNumber : -1;

        public static float Scale(VRRig rig) => Mathf.Max(0.2f, rig.scaleFactor);

        public static Vector3 Hand(VRRig rig, bool left) => (left ? rig.leftHand : rig.rightHand).rigTarget.position;

        // The drawn index fingertip: just past the last finger bone along it; the hand without them.
        public static Vector3 IndexTip(VRRig rig, bool left)
        {
            VRMapIndex i = left ? rig.leftIndex : rig.rightIndex;
            if (i == null || i.fingerBone2 == null || i.fingerBone3 == null) return Hand(rig, left);
            return i.fingerBone3.position + (i.fingerBone3.position - i.fingerBone2.position) * 0.8f;
        }

        public static Quaternion HandTurn(VRRig rig, bool left) => (left ? rig.leftHand : rig.rightHand).rigTarget.rotation;

        public static Transform ShoulderBone(VRRig rig, bool left) => left ? Of(rig).ShoulderL : Of(rig).ShoulderR;

        public static Vector3 Shoulder(VRRig rig, bool left)
        {
            Transform s = ShoulderBone(rig, left);
            return s != null ? s.position : rig.transform.position;
        }

        public static Transform HandBone(VRRig rig, bool left) => left ? Of(rig).HandL : Of(rig).HandR;

        public static Transform ForearmBone(VRRig rig, bool left) => left ? Of(rig).ForeL : Of(rig).ForeR;

        // The torso's own mesh bone, a leaf: scaling it stretches only the torso.
        public static Transform BodyLeaf(VRRig rig) => Of(rig).BodyLeaf;

        // The real head bone (the neck end); scaling it hides the head with its face and hats.
        public static Transform HeadBone(VRRig rig) => Of(rig).Head;

        // The head as a ball, world: from the mesh's own head vertices, so it fits whatever size the head is.
        public static bool HeadShape(VRRig rig, out Vector3 center, out float radius)
        {
            Limbs l = Of(rig);
            center = Vector3.zero; radius = 0f;
            if (l.HeadLeaf == null || l.HeadRadius <= 0f) return false;
            center = l.HeadLeaf.TransformPoint(l.HeadCenter);
            radius = l.HeadRadius * l.HeadLeaf.lossyScale.x;
            if (!hidden.ContainsKey(l.Head)) l.HeadWorldScale = l.HeadLeaf.lossyScale.x;
            return true;
        }

        // The joint a part tears at: the shoulder for a whole arm, the elbow (the forearm bone) for a forearm, the neck for the head.
        public static Transform TearBone(VRRig rig, Part part) =>
            part == Part.Body ? null : part == Part.Head ? HeadBone(rig)
            : BodyState.IsForearm(part) ? ForearmBone(rig, BodyState.IsLeft(part)) : ShoulderBone(rig, BodyState.IsLeft(part));

        // Where the head meets the body: the bottom of the head ball. The head bone itself sits at the body's middle.
        // A hidden head is scaled to nothing, so then its ball is worked out at the size it had.
        public static Vector3 Neck(VRRig rig)
        {
            Limbs l = Of(rig);
            if (l.Head != null && l.HeadLeaf != null && l.HeadRadius > 0f && hidden.ContainsKey(l.Head))
                return Unhidden(l.Head, l.HeadLeaf, l.HeadCenter) - rig.transform.up * (l.HeadRadius * l.HeadWorldScale);
            Vector3 c; float r;
            return HeadShape(rig, out c, out r) ? c - rig.transform.up * r : rig.transform.position;
        }

        // The head ball's radius at the size it was last shown (world).
        public static float HeadSize(VRRig rig) { Limbs l = Of(rig); return l.HeadRadius * l.HeadWorldScale; }

        // Where the upper arm starts, also while the arm is hidden (its bones then sit collapsed at the shoulder bone, by the spine).
        public static Vector3 ArmRoot(VRRig rig, bool left)
        {
            Limbs l = Of(rig);
            Transform s = left ? l.ShoulderL : l.ShoulderR, u = left ? l.UpperL : l.UpperR;
            return u == null ? Shoulder(rig, left) : Unhidden(s, u, Vector3.zero);
        }

        // Where `local` under `under` would be if `bone` had the scale it had before it was hidden.
        static Vector3 Unhidden(Transform bone, Transform under, Vector3 local)
        {
            Vector3 scale;
            if (bone == null || bone.parent == null || !hidden.TryGetValue(bone, out scale)) return under.TransformPoint(local);
            Vector3 p = local;
            Transform t = under;
            for (; t != null && t != bone; t = t.parent) p = t.localPosition + t.localRotation * Vector3.Scale(t.localScale, p);
            if (t == null) return under.TransformPoint(local);
            return bone.parent.TransformPoint(bone.localPosition + bone.localRotation * Vector3.Scale(scale, p));
        }

        // Where a part hangs from, for telling which of two hands on it holds further out.
        public static Vector3 Root(VRRig rig, Part part) => part == Part.Head ? Neck(rig) : Shoulder(rig, BodyState.IsLeft(part));

        public static void ArmBones(VRRig rig, bool left, out Transform upper, out Transform fore, out Transform hand)
        {
            Limbs l = Of(rig);
            upper = left ? l.UpperL : l.UpperR;
            fore = left ? l.ForeL : l.ForeR;
            hand = left ? l.HandL : l.HandR;
        }

        // The mesh's own upper arm and forearm bones, leaves: scaling one lengthens only that stretch of skin, nothing under it.
        public static void ArmLeaves(VRRig rig, bool left, out Transform upper, out Transform fore)
        {
            Limbs l = Of(rig);
            upper = left ? l.UpperLeafL : l.UpperLeafR;
            fore = left ? l.ForeLeafL : l.ForeLeafR;
        }

        public static Vector3 Palm(VRRig rig, bool left)
        {
            Transform t = (left ? rig.leftHand : rig.rightHand).rigTarget;
            return t.position + t.up * (Settings.PalmOffset * Scale(rig));
        }

        // A spot on a body: which part it belongs to, the bone it moves with, the surface point and how far away it is.
        public struct Hit { public Part Part; public string Shape; public Transform Bone; public Vector3 Point; public float Distance, Rank; }

        // The nearest surface of any part still on; negative distances are inside.
        public static bool Nearest(Vector3 p, VRRig rig, byte flags, out Hit best)
        {
            best = new Hit { Distance = float.MaxValue, Rank = float.MaxValue };
            for (byte i = 0; i < BodyState.PartCount; i++)
                if (BodyState.On(flags, (Part)i)) NearestOn(p, rig, (Part)i, ref best);
            return best.Bone != null;
        }

        public static float DistanceToPart(Vector3 p, VRRig rig, Part part)
        {
            var best = new Hit { Distance = float.MaxValue, Rank = float.MaxValue };
            NearestOn(p, rig, part, ref best);
            return best.Distance;
        }

        // A whole arm is grabbed by its upper arm, a forearm by the forearm reaching over the hand; the body is one upright capsule.
        static void NearestOn(Vector3 p, VRRig rig, Part part, ref Hit best)
        {
            float k = Scale(rig);
            Limbs l = Of(rig);
            if (part == Part.Head)
            {
                Vector3 hc; float hr;
                if (l.Head != null && HeadShape(rig, out hc, out hr)) Consider(ref best, p, part, "head", l.Head, hc, hc, hr);
                return;
            }
            if (part == Part.Body)
            {
                if (rig.mainSkin == null || rig.mainSkin.sharedMesh == null) return;
                Vector3 c; float r, h;
                Torso(rig.mainSkin, out c, out r, out h);
                Vector3 up = rig.transform.up, half = up * Mathf.Max(0f, h * 0.5f - r), top = c + half;
                // The mesh's height runs to the top of the head: the torso ends at the neck, so the head is its own part.
                if (l.Head != null && l.HeadRadius > 0f) top = c + up * Mathf.Clamp(Vector3.Dot(Neck(rig) - c, up) - r, -half.magnitude, half.magnitude);
                Consider(ref best, p, part, "torso", rig.mainSkin.transform, c - half, top, r);
                return;
            }
            bool left = BodyState.IsLeft(part);
            Transform upper = left ? l.UpperL : l.UpperR, fore = left ? l.ForeL : l.ForeR, hand = left ? l.HandL : l.HandR;
            if (upper == null || fore == null || hand == null) return;
            if (!BodyState.IsForearm(part)) { Consider(ref best, p, part, "upper arm", upper, upper.position, fore.position, Settings.UpperArmRadius * k); return; }
            Vector3 fingers = hand.position + (hand.position - fore.position).normalized * (Settings.HandLength * k);
            Consider(ref best, p, part, "forearm", fore, fore.position, fingers, Settings.ForearmRadius * k);
        }

        // Ranked by Shapes.Rank; the real distance is kept for the reach check.
        static void Consider(ref Hit best, Vector3 p, Part part, string shape, Transform bone, Vector3 a, Vector3 b, float r)
        {
            float d = Shapes.CapsuleDistance(p, a, b, r), rank = Shapes.Rank(d, r);
            if (rank < best.Rank)
                best = new Hit { Part = part, Shape = shape, Bone = bone, Point = Shapes.CapsuleSurface(p, a, b, r), Distance = d, Rank = rank };
        }

        // From the body mesh's rest size (a skinned renderer's live bounds can be far larger than the body). World units.
        public static void Torso(SkinnedMeshRenderer skin, out Vector3 center, out float radius, out float height)
        {
            Bounds mb = skin.sharedMesh.bounds;
            Vector3 size = Vector3.Scale(mb.size, skin.transform.lossyScale);
            center = skin.transform.TransformPoint(mb.center);
            radius = Mathf.Clamp(Mathf.Min(size.x, size.z) * 0.35f, 0.1f, 0.3f);
            height = Mathf.Clamp(size.y * 0.9f, 0.4f, 1.2f);
        }

        // shoulder.L carries upper arm and forearm, forearm.L only the forearm, and hand.L hangs off the rig root, so it goes with either.
        public static void SetArmShown(VRRig rig, bool left, bool arm, bool forearm)
        {
            Limbs l = Of(rig);
            SetShown(left ? l.ShoulderL : l.ShoulderR, arm);
            SetShown(left ? l.ForeL : l.ForeR, forearm);
            SetShown(left ? l.HandL : l.HandR, arm && forearm);
        }

        public static void SetHeadShown(VRRig rig, bool shown) => SetShown(Of(rig).Head, shown);

        // Every hidden part at full size for a moment, then hidden again: a hidden part bakes squashed to a point.
        public static void ShowHidden(bool show)
        {
            foreach (var kv in hidden) if (kv.Key != null) kv.Key.localScale = show ? kv.Value : Vector3.one * HiddenScale;
        }

        // Whether a bone hangs under a hidden one: its part is gone.
        public static bool Gone(Transform bone)
        {
            for (Transform t = bone; t != null; t = t.parent) if (hidden.ContainsKey(t)) return true;
            return false;
        }

        public static void ShowAll()
        {
            foreach (var kv in hidden) if (kv.Key != null) kv.Key.localScale = kv.Value;
            hidden.Clear();
            limbs.Clear();
        }

        static void SetShown(Transform t, bool shown)
        {
            if (t == null) return;
            Vector3 scale;
            bool isHidden = hidden.TryGetValue(t, out scale);
            if (shown && isHidden) { t.localScale = scale; hidden.Remove(t); }
            else if (!shown && !isHidden) { hidden[t] = t.localScale; t.localScale = Vector3.one * HiddenScale; }
        }

        // The body mesh's "<bone>_new" bones are leaves under the real rig bones, so the real bone is their parent.
        static Limbs Of(VRRig rig)
        {
            Limbs l;
            if (limbs.TryGetValue(rig, out l) && l.ShoulderL != null) return l;
            l = new Limbs();
            if (rig.mainSkin != null)
                foreach (Transform b in rig.mainSkin.bones)
                {
                    if (b == null || b.parent == null) continue;
                    switch (b.name)
                    {
                        case "shoulder.L_new": l.ShoulderL = b.parent; break;
                        case "upper_arm.L_new": l.UpperL = b.parent; l.UpperLeafL = b; break;
                        case "forearm.L_new": l.ForeL = b.parent; l.ForeLeafL = b; break;
                        case "hand.L_new": l.HandL = b.parent; break;
                        case "shoulder.R_new": l.ShoulderR = b.parent; break;
                        case "upper_arm.R_new": l.UpperR = b.parent; l.UpperLeafR = b; break;
                        case "forearm.R_new": l.ForeR = b.parent; l.ForeLeafR = b; break;
                        case "hand.R_new": l.HandR = b.parent; break;
                        case "body_new": l.BodyLeaf = b; break;
                        case "head_new": l.Head = b.parent; l.HeadLeaf = b; break;
                    }
                }
            if (l.ShoulderL == null) LogManager.Warn("no arm bones found on " + rig.name);
            MeasureHead(rig.mainSkin, l);
            limbs[rig] = l;
            return l;
        }

        // The middle of the vertices the head bone moves most, and their mean distance from it, in the head bone's rest space.
        static void MeasureHead(SkinnedMeshRenderer skin, Limbs l)
        {
            Mesh mesh = skin != null ? skin.sharedMesh : null;
            if (mesh == null || !mesh.isReadable || l.HeadLeaf == null) return;
            int head = System.Array.IndexOf(skin.bones, l.HeadLeaf);
            Matrix4x4[] binds = mesh.bindposes;
            if (head < 0 || head >= binds.Length) return;
            Vector3[] v = mesh.vertices;
            BoneWeight[] w = mesh.boneWeights;
            var points = new List<Vector3>();
            for (int i = 0; i < v.Length && i < w.Length; i++)
                if (Heaviest(w[i]) == head) points.Add(binds[head].MultiplyPoint3x4(v[i]));
            if (points.Count < 8) return;
            Vector3 sum = Vector3.zero;
            foreach (var p in points) sum += p;
            l.HeadCenter = sum / points.Count;
            float d = 0f;
            foreach (var p in points) d += Vector3.Distance(p, l.HeadCenter);
            l.HeadRadius = d / points.Count;
        }

        public static int Heaviest(BoneWeight w)
        {
            int best = w.boneIndex0; float bw = w.weight0;
            if (w.weight1 > bw) { best = w.boneIndex1; bw = w.weight1; }
            if (w.weight2 > bw) { best = w.boneIndex2; bw = w.weight2; }
            if (w.weight3 > bw) best = w.boneIndex3;
            return best;
        }
    }
}

using System;
using System.Collections.Generic;
using GorillaLocomotion;
using UnityEngine;

namespace MonkeRip
{
    // The dummy tool (picked in the menu): hold right grip with your index finger out and a line leaves your
    // fingertip; a see-through copy of the dummy stands where it points, facing you, red where it cannot go (too steep, no room,
    // nothing in reach); the trigger puts a dummy there. A hand holding something shows no line.
    public static class Placer
    {
        static readonly Color Ok = new Color(0.35f, 0.85f, 1f, 0.3f), No = new Color(1f, 0.3f, 0.25f, 0.3f);

        static GameObject ghost;
        static Mesh ghostMesh;
        static Material ghostMat, lineMat;
        static LineRenderer line;
        static bool aiming, hooked, triggerWas, fingerKnown;
        static Vector3 tipLocal, dirLocal, feetLocal, torsoLocal;
        static float torsoRadius, torsoHeight;

        // The last aim, from the frame before: where the dummy's root would go and why it cannot (null: it can).
        public static Vector3 RootAt { get; private set; }
        public static Quaternion RootTurn { get; private set; }
        public static string Why { get; private set; } = "not aiming";

        public static void Tick()
        {
            if (!hooked) { Application.onBeforeRender += Draw; hooked = true; }
            ControllerInputPoller input = ControllerInputPoller.instance;
            VRRig rig = ArmUtilities.LocalRig;
            bool want = Menu.Tool == Tool.Dummy && input != null && rig != null && rig.mainSkin != null && input.rightGrab && HandHold.Body(false) == null;
            if (want && !aiming) Begin(rig);
            aiming = want;
            bool trigger = input != null && input.rightControllerIndexFloat > 0.5f;
            if (aiming && trigger && !triggerWas) Place();
            triggerWas = trigger;
        }

        static void Place()
        {
            if (Why != null) { LogManager.Info("dummy not placed: " + Why); GorillaTagger.Instance.StartVibration(false, 0.1f, 0.03f); return; }
            Dummies.Spawn(RootAt, RootTurn);
            GorillaTagger.Instance.StartVibration(false, 0.35f, 0.05f);
        }

        // A see-through copy of your monkey as it stands now, in your body's frame (a dummy is a copy of it, so it lines up).
        static void Begin(VRRig rig)
        {
            fingerKnown = false;
            if (ghost == null) Make();
            SkinnedMeshRenderer skin = rig.mainSkin;
            Transform body = skin.transform.parent;
            var baked = new Mesh();
            skin.BakeMesh(baked, true);
            Vector3[] v = baked.vertices;
            Quaternion toBody = Quaternion.Inverse(body.rotation);
            for (int i = 0; i < v.Length; i++) v[i] = toBody * (skin.transform.position + skin.transform.rotation * v[i] - body.position);
            var tris = new List<int>();
            for (int s = 0; s < baked.subMeshCount; s++) tris.AddRange(baked.GetTriangles(s));
            UnityEngine.Object.Destroy(baked);
            ghostMesh.Clear();
            if (v.Length > 65000) ghostMesh.indexFormat = UnityEngine.Rendering.IndexFormat.UInt32;
            ghostMesh.vertices = v;
            ghostMesh.SetTriangles(tris, 0);
            ghostMesh.RecalculateBounds();
            Vector3 c;
            ArmUtilities.Torso(skin, out c, out torsoRadius, out torsoHeight);
            torsoLocal = toBody * (c - body.position);
            feetLocal = toBody * (c - Vector3.up * (torsoHeight * 0.5f) - body.position);
        }

        static void Make()
        {
            Shader sprites = Shader.Find("Sprites/Default");
            ghostMesh = new Mesh { name = "MonkeRip ghost" };
            ghostMesh.MarkDynamic();
            ghost = new GameObject("MonkeRip ghost");
            ghost.AddComponent<MeshFilter>().sharedMesh = ghostMesh;
            var r = ghost.AddComponent<MeshRenderer>();
            ghostMat = new Material(sprites);
            r.sharedMaterial = ghostMat;
            r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            r.receiveShadows = false;
            ghost.SetActive(false);
            var lineObject = new GameObject("MonkeRip aim line");
            line = lineObject.AddComponent<LineRenderer>();
            lineMat = new Material(sprites);
            line.sharedMaterial = lineMat;
            line.useWorldSpace = true;
            line.positionCount = 2;
            line.widthMultiplier = 0.004f;
            line.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            line.enabled = false;
        }

        // After the game's arm IK, so the line starts at the finger as drawn.
        static void Draw()
        {
            try
            {
                VRRig rig = ArmUtilities.LocalRig;
                if (!aiming || line == null || rig == null || !GTPlayer.hasInstance) { Hide(); return; }
                Vector3 tip, dir;
                Aim(rig, out tip, out dir);
                float k = ArmUtilities.Scale(rig);
                int mask = GTPlayer.Instance.locomotionEnabledLayers.value & ~(1 << Layers.Debris);
                Vector3 end = tip + dir * (Settings.PlaceRange * k);
                RaycastHit hit;
                bool found = Physics.Raycast(tip, dir, out hit, Settings.PlaceRange * k, mask, QueryTriggerInteraction.Ignore);
                if (found)
                {
                    end = hit.point;
                    Transform body = rig.mainSkin.transform.parent;
                    Vector3 facing = Vector3.ProjectOnPlane(GTPlayer.Instance.headCollider.transform.position - hit.point, Vector3.up);
                    if (facing.sqrMagnitude < 1e-6f) facing = -Vector3.ProjectOnPlane(body.forward, Vector3.up);
                    float turn = Vector3.SignedAngle(Vector3.ProjectOnPlane(body.forward, Vector3.up), facing, Vector3.up);
                    RootTurn = Quaternion.AngleAxis(turn, Vector3.up) * Quaternion.FromToRotation(body.up, Vector3.up) * body.rotation;
                    RootAt = hit.point + Vector3.up * 0.01f - RootTurn * feetLocal;
                    // Room for an upright body: a capsule from just above the surface to the head, a little slimmer than the torso.
                    Vector3 axis = RootTurn * (torsoLocal - feetLocal);
                    float r = torsoRadius * 0.8f;
                    Vector3 low = hit.point + Vector3.up * (r + 0.06f * k), high = hit.point + axis.normalized * Mathf.Max(axis.magnitude * 2f - r, r + 0.07f * k);
                    Why = hit.normal.y < Settings.PlaceSlope ? "too steep"
                        : Physics.CheckCapsule(low, high, r, mask, QueryTriggerInteraction.Ignore) ? "no room" : null;
                    ghost.transform.SetPositionAndRotation(RootAt, RootTurn);
                }
                else Why = "nothing in reach";
                if (ghost.activeSelf != found) ghost.SetActive(found);
                Color c = Why == null ? Ok : No;
                ghostMat.color = c;
                line.startColor = new Color(c.r, c.g, c.b, 0.9f);
                line.endColor = new Color(c.r, c.g, c.b, 0.5f);
                line.SetPosition(0, tip);
                line.SetPosition(1, end);
                line.enabled = true;
            }
            catch (Exception e) { LogManager.Error("placer: " + e.Message); aiming = false; Hide(); }
        }

        // From the fingertip along the finger. Pulling the trigger curls the drawn finger, so the aim is kept from while it was
        // straight (trigger up), in the hand's own frame: the line holds still as you squeeze, like a trigger finger.
        static void Aim(VRRig rig, out Vector3 tip, out Vector3 dir)
        {
            VRMapIndex index = rig.rightIndex;
            Transform b1 = index != null ? index.fingerBone1 : null, b3 = index != null ? index.fingerBone3 : null;
            Transform hand = b1 != null ? b1.parent : null;
            if (hand == null || b3 == null)
            {
                Transform t = rig.rightHand.rigTarget;   // its +Y runs along the fingers
                tip = t.position + t.up * (0.1f * ArmUtilities.Scale(rig));
                dir = t.up;
                return;
            }
            if (!fingerKnown || ControllerInputPoller.instance.rightControllerIndexFloat < 0.1f)
            {
                tipLocal = hand.InverseTransformPoint(ArmUtilities.IndexTip(rig, false));
                dirLocal = hand.InverseTransformDirection((b3.position - b1.position).normalized);
                fingerKnown = true;
            }
            tip = hand.TransformPoint(tipLocal);
            dir = hand.TransformDirection(dirLocal).normalized;
        }

        static void Hide()
        {
            if (line != null && line.enabled) line.enabled = false;
            if (ghost != null && ghost.activeSelf) ghost.SetActive(false);
            if (!aiming) Why = "not aiming";
        }

        public static void Dispose()
        {
            if (hooked) { Application.onBeforeRender -= Draw; hooked = false; }
            foreach (UnityEngine.Object o in new UnityEngine.Object[] { ghost, ghostMesh, ghostMat, lineMat, line != null ? line.gameObject : null })
                if (o != null) UnityEngine.Object.Destroy(o);
            ghost = null; ghostMesh = null; ghostMat = lineMat = null; line = null;
            aiming = false;
        }
    }
}

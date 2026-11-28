using System;
using System.Collections.Generic;
using UnityEngine;

namespace MonkeRip
{
    // Where a punch or slam landed: a hole in the skin the stain overlay draws (MonkeRip/Skin: the eye looks into a wet bowl under
    // the fur), riding the bone it hit; a new hit near an old one grows it (GILLA). Without our shaders, a flat dark patch instead.
    public static class Wounds
    {
        sealed class Wound
        {
            public Transform On; public Vector3 At, Axis, Side; public float Radius, First, Seed, Size;
            public int Actor; public Part Part; public Renderer Overlay; public GameObject Mark;
        }

        const int Max = 8;   // per overlay, as the shader takes; the newest win
        static readonly List<Wound> all = new List<Wound>();
        static readonly Dictionary<Renderer, List<Wound>> byOverlay = new Dictionary<Renderer, List<Wound>>();
        static readonly HashSet<Renderer> shown = new HashSet<Renderer>();
        static readonly Vector4[] pos = new Vector4[Max], axis = new Vector4[Max], side = new Vector4[Max];
        static MaterialPropertyBlock block;
        static bool hooked;
        static Material look;

        static Material Look
        {
            get
            {
                if (look != null) return look;
                look = new Material(Pieces.FleshMaterial);
                look.SetColor("_BaseColor", new Color(0.16f, 0f, 0.01f));
                return look;
            }
        }

        public static float SizeOf(Part part) => part == Part.Head ? Settings.WoundHead : part == Part.Body ? Settings.WoundTorso : Settings.WoundArm;

        // A hit at `at` (world) on `bone`, its surface facing `normal`. actor 0: on a loose piece.
        public static void Hit(Transform bone, Vector3 at, Vector3 normal, float size, int actor, Part part, int layer)
        {
            if (bone == null) return;
            all.RemoveAll(w => w.On == null);
            foreach (var w in all)
            {
                if (w.On != bone || !Blows.Joins(Vector3.Distance(w.On.TransformPoint(w.At), at), w.Radius)) continue;
                w.Radius = Blows.Grow(w.Radius, w.First);
                if (w.Mark != null) Fit(w);
                LogManager.Info("wound on " + part + " grew to " + (w.Radius * 100f).ToString("F1") + " cm");
                return;
            }
            Vector3 point = at, n = normal;
            Renderer overlay = !Looks.Ready ? null : actor == 0 ? Stains.PieceOverlay(bone.gameObject, at, out point, out n) : Stains.Overlay(ArmUtilities.RigOf(actor), at, out point, out n);
            if (overlay == null) { Patch(bone, at, normal, size, actor, part, layer); return; }
            if (n.sqrMagnitude < 1e-8f) n = normal;
            var wound = new Wound { Overlay = overlay, Radius = size, First = size, Actor = actor, Part = part, Seed = SeedOf(point) };
            Attach(wound, bone, point, n);
            all.Add(wound);
            if (!hooked) { Application.onBeforeRender += Draw; hooked = true; }
            LogManager.Info("wound on " + part + ": " + (size * 100f).ToString("F1") + " cm hole, " + Vector3.Distance(point, at).ToString("F3") + " m from the hit");
        }

        static void Attach(Wound w, Transform on, Vector3 point, Vector3 normal)
        {
            Vector3 n = normal.normalized, s = Vector3.Cross(n, Mathf.Abs(n.y) < 0.9f ? Vector3.up : Vector3.right).normalized;
            w.On = on;
            w.At = on.InverseTransformPoint(point);
            w.Axis = on.InverseTransformDirection(n);
            w.Side = on.InverseTransformDirection(s);
            w.Size = Mathf.Abs(on.lossyScale.x);
        }

        // The same on every screen for the same spot (GILLA rounds it to 1/9000 m).
        static float SeedOf(Vector3 p) => Noise.Hash(Mathf.RoundToInt(p.x * 9000f), Mathf.RoundToInt(p.y * 9000f), Mathf.RoundToInt(p.z * 9000f), 5) * 997f;

        // A part torn off takes its wounds along: each goes to the link nearest it, if it lies on this piece's skin.
        public static void Carry(int actor, Func<Part, bool> belongs, GameObject root, Rigidbody[] links)
        {
            Renderer overlay = Stains.OverlayOf(root);
            MeshFilter filter = root != null ? root.GetComponent<MeshFilter>() : null;
            if (overlay == null || filter == null || links == null || links.Length == 0) return;
            Vector3[] skin = null;
            foreach (var w in all)
            {
                if (w.On == null || w.Mark != null || w.Actor != actor || w.Actor == 0 || !belongs(w.Part)) continue;
                Vector3 c = w.On.TransformPoint(w.At), n = w.On.TransformDirection(w.Axis);
                if (skin == null) skin = filter.sharedMesh.vertices;
                Vector3 local = root.transform.InverseTransformPoint(c);
                float best = float.MaxValue;
                foreach (var v in skin) best = Mathf.Min(best, (v - local).sqrMagnitude);
                if (best > Mathf.Pow(Mathf.Max(0.5f * w.Radius, 0.015f), 2f)) continue;
                Rigidbody near = links[0];
                foreach (var l in links) if (Distance(l, c) < Distance(near, c)) near = l;
                Attach(w, near.transform, c, n);
                w.Actor = 0;
                w.Overlay = overlay;
            }
        }

        static float Distance(Rigidbody body, Vector3 p)
        {
            Collider c = body.GetComponent<Collider>();
            return c != null ? Vector3.Distance(c.ClosestPoint(p), p) : Vector3.Distance(body.position, p);
        }

        // Every frame after the game's own posing, so a hole sits where the skin is drawn: each overlay gets its wounds in world space.
        static void Draw()
        {
            try
            {
                if (block == null) block = new MaterialPropertyBlock();
                foreach (var list in byOverlay.Values) list.Clear();
                foreach (var w in all)
                {
                    if (w.On == null || w.Overlay == null || w.Mark != null) continue;
                    if (Mathf.Abs(w.On.lossyScale.x) < 0.05f * w.Size) continue;   // a hidden part's wound hides with it
                    List<Wound> list;
                    if (!byOverlay.TryGetValue(w.Overlay, out list)) byOverlay[w.Overlay] = list = new List<Wound>();
                    list.Add(w);
                }
                var gone = new List<Renderer>();
                foreach (var kv in byOverlay)
                {
                    if (kv.Key == null) { gone.Add(kv.Key); continue; }
                    List<Wound> list = kv.Value;
                    if (list.Count == 0 && !shown.Contains(kv.Key)) continue;
                    int first = Mathf.Max(0, list.Count - Max), count = list.Count - first;
                    for (int i = 0; i < Max; i++)
                    {
                        if (i >= count) { pos[i] = axis[i] = side[i] = Vector4.zero; continue; }
                        Wound w = list[first + i];
                        Vector3 c = w.On.TransformPoint(w.At), n = w.On.TransformDirection(w.Axis).normalized;
                        Vector3 s = Vector3.ProjectOnPlane(w.On.TransformDirection(w.Side), n).normalized;
                        pos[i] = new Vector4(c.x, c.y, c.z, w.Radius);
                        axis[i] = new Vector4(n.x, n.y, n.z, w.Radius * Settings.WoundDepth);
                        side[i] = new Vector4(s.x, s.y, s.z, w.Seed);
                    }
                    kv.Key.GetPropertyBlock(block);
                    block.SetVectorArray("_WoundPos", pos);
                    block.SetVectorArray("_WoundAxis", axis);
                    block.SetVectorArray("_WoundSide", side);
                    block.SetFloat("_WoundCount", count);
                    kv.Key.SetPropertyBlock(block);
                    if (count > 0) shown.Add(kv.Key); else shown.Remove(kv.Key);
                }
                foreach (var r in gone) { byOverlay.Remove(r); shown.Remove(r); }
            }
            catch (Exception e) { LogManager.Error("wounds: " + e.Message); }
        }

        // Without our shaders: a flattened dark ball on the bone.
        static void Patch(Transform bone, Vector3 at, Vector3 normal, float size, int actor, Part part, int layer)
        {
            var mark = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            UnityEngine.Object.Destroy(mark.GetComponent<Collider>());
            mark.name = "MonkeRip wound";
            mark.layer = layer;
            mark.GetComponent<Renderer>().sharedMaterial = Look;
            mark.transform.SetParent(bone, false);
            mark.transform.SetPositionAndRotation(at, Quaternion.FromToRotation(Vector3.up, normal.sqrMagnitude > 1e-8f ? normal : Vector3.up));
            var wound = new Wound { On = bone, At = bone.InverseTransformPoint(at), Mark = mark, Radius = size, First = size, Actor = actor, Part = part };
            Fit(wound);
            all.Add(wound);
        }

        static void Fit(Wound w)
        {
            float k = Mathf.Max(1e-4f, w.Mark.transform.parent.lossyScale.x);
            w.Mark.transform.localScale = new Vector3(2f * w.Radius, 0.6f * w.Radius, 2f * w.Radius) / k;
        }

        // A part that grew back comes back clean (a whole arm takes its forearm's wounds too); null part: the whole body.
        public static void Clear(int actor, Part? part)
        {
            for (int i = all.Count - 1; i >= 0; i--)
            {
                Wound w = all[i];
                if (w.Actor != actor || w.Actor == 0) continue;
                bool armOf = part != null && !BodyState.IsForearm(part.Value) && BodyState.IsArm(part.Value)
                    && BodyState.IsArm(w.Part) && BodyState.IsLeft(w.Part) == BodyState.IsLeft(part.Value);
                if (part != null && w.Part != part.Value && !armOf) continue;
                if (w.Mark != null) UnityEngine.Object.Destroy(w.Mark);
                all.RemoveAt(i);
            }
        }

        public static void ClearAll()
        {
            foreach (var w in all) if (w.Mark != null) UnityEngine.Object.Destroy(w.Mark);
            all.Clear();
            if (block == null) block = new MaterialPropertyBlock();
            foreach (var r in shown)
            {
                if (r == null) continue;
                r.GetPropertyBlock(block);
                block.SetFloat("_WoundCount", 0f);
                r.SetPropertyBlock(block);
            }
            shown.Clear();
            byOverlay.Clear();
            if (hooked) { Application.onBeforeRender -= Draw; hooked = false; }
        }
    }
}

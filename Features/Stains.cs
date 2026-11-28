using System.Collections.Generic;
using UnityEngine;

namespace MonkeRip
{
    // Blood on bodies (never fades, not see-through, darker with more): a Size x Size stain texture per body in the fur's own
    // texture space (unique there: about 1 % of its texels are shared), so a stain rides the skin. Drawn by a second skinned renderer
    // sharing the body's mesh and bones, over the fur. Each texel only ever gets more blood.
    public static class Stains
    {
        // Size px per texture unit; the texture spans two units each way, because the chest and ears sit beside the fur's unit
        // (u 1.1-1.9 and v 1.1-1.8; uvcheck), so they get blood and wounds too.
        const int Size = 256, Span = 2, Side = Size * Span;
        static readonly Color Fresh = new Color(0.42f, 0.03f, 0.035f), Soaked = new Color(0.16f, 0.01f, 0.012f);

        sealed class Stain
        {
            public SkinnedMeshRenderer Body, Overlay;
            public Texture2D Tex;
            public Material Mat;
            public byte[] Amount = new byte[Side * Side];
            public Color32[] Px = new Color32[Side * Side];
            public bool Dirty, Ours, Wet;   // Ours: drawn by MonkeRip/Skin (r blood, g wetness) instead of plain colours
            public float DriedAt;
            public Mesh Baked;
            public Vector3[] Pose, PoseNormals;
            public bool[] Shown;
            public float PosedAt = -1f, LitAt = -1f;
        }

        // Per body mesh: the fur's vertices, each vertex's texture-units-per-metre and its neighbours.
        sealed class Layout { public int[] Fur; public Vector2[] Uv; public float[] Density; public List<int>[] Near; }

        static readonly Dictionary<SkinnedMeshRenderer, Stain> stains = new Dictionary<SkinnedMeshRenderer, Stain>();
        static readonly Dictionary<Mesh, Layout> layouts = new Dictionary<Mesh, Layout>();
        static readonly List<Stain> dirty = new List<Stain>();
        static Material clear;

        // Blood lands on a body at `at` (world), `radius` m across, `amount` 0-1 of a full soak.
        public static void Hit(VRRig rig, Vector3 at, float radius, float amount)
        {
            if (rig == null || rig.mainSkin == null || rig.mainSkin.sharedMesh == null || !rig.mainSkin.sharedMesh.isReadable) return;
            Stain s = Get(rig.mainSkin);
            Layout l = LayoutOf(s.Body.sharedMesh);
            if (l.Fur.Length == 0) return;
            if (Time.time - s.PosedAt > 0.15f) Pose(s, l);
            Vector3 local = Quaternion.Inverse(s.Body.transform.rotation) * (at - s.Body.transform.position);
            int best = -1;
            float bestD = float.MaxValue;
            foreach (int v in l.Fur)
            {
                if (!s.Shown[v]) continue;
                float d = (s.Pose[v] - local).sqrMagnitude;
                if (d < bestD) { bestD = d; best = v; }
            }
            if (best < 0 || bestD > 0.25f * 0.25f) return;   // nowhere near this body
            PaintAt(s, l, best, radius, amount);
        }

        // Blood on the posed body's vertex `best`.
        static void PaintAt(Stain s, Layout l, int best, float radius, float amount)
        {
            // Downhill on the body now, in texture space: towards the neighbour lowest in the world.
            Vector2 down = Vector2.zero;
            float lowest = float.MaxValue;
            foreach (int n in l.Near[best])
            {
                float y = (s.Body.transform.rotation * s.Pose[n]).y;
                if (y < lowest && (l.Uv[n] - l.Uv[best]).sqrMagnitude > 1e-10f) { lowest = y; down = (l.Uv[n] - l.Uv[best]).normalized; }
            }
            // Texture units per metre right there, from the body at world size (the mesh's own units are not metres).
            float sum = 0f; int count = 0;
            foreach (int n in l.Near[best])
            {
                float metres = (s.Pose[n] - s.Pose[best]).magnitude;
                if (metres > 1e-4f) { sum += (l.Uv[n] - l.Uv[best]).magnitude / metres; count++; }
            }
            Brush(s, l.Uv[best], radius * (count > 0 ? sum / count : 1f), down, amount);
        }

        // The body as it is drawn now. A hidden part is scaled to nothing, so its vertices collapse onto the joint: those are not
        // shown, or a stump's blood would be painted onto the missing arm.
        static void Pose(Stain s, Layout l)
        {
            s.Body.BakeMesh(s.Baked, true);
            s.Pose = s.Baked.vertices;
            s.PoseNormals = s.Baked.normals;
            s.PosedAt = Time.time;
            if (s.Shown == null || s.Shown.Length != s.Pose.Length) s.Shown = new bool[s.Pose.Length];
            foreach (int v in l.Fur)
            {
                bool shown = false;
                foreach (int n in l.Near[v]) if ((s.Pose[n] - s.Pose[v]).sqrMagnitude > 0.002f * 0.002f) { shown = true; break; }
                s.Shown[v] = shown;
            }
        }

        // A splash (GILLA): a main lobe with 4-7 smaller ones, 6-12 thrown streaks, 1-3 drips running downhill; r in texture units.
        static void Brush(Stain s, Vector2 c, float r, Vector2 down, float amount)
        {
            r = Mathf.Clamp(r, 1.5f / Size, 0.08f);
            Blot(s, c, r, amount);
            int lobes = Random.Range(4, 8);
            for (int i = 0; i < lobes; i++) Blot(s, c + Random.insideUnitCircle * (r * 1.4f), r * Random.Range(0.25f, 0.5f), amount);
            int streaks = Random.Range(6, 13);
            for (int i = 0; i < streaks; i++)
            {
                Vector2 dir = Random.insideUnitCircle.normalized;
                float len = r * Random.Range(1.3f, 2.6f);
                for (float t = r * 0.8f; t < len; t += 1f / Size) Blot(s, c + dir * t, Mathf.Max(0.6f / Size, r * 0.12f * (1f - t / len)), amount * 0.7f);
            }
            if (down == Vector2.zero || amount < 0.3f) return;
            int drips = Random.Range(1, 4);
            for (int i = 0; i < drips; i++)
            {
                Vector2 from = c + Random.insideUnitCircle * r * 0.7f;
                float len = r * Random.Range(2f, 4f);
                for (float t = 0f; t < len; t += 0.7f / Size) Blot(s, from + down * t, Mathf.Max(0.6f / Size, r * 0.14f * (1f - 0.5f * t / len)), amount * 0.8f);
            }
        }

        // More blood in a soft round spot; each texel only ever gets more.
        static void Blot(Stain s, Vector2 c, float r, float amount)
        {
            float px = r * Size;
            int cx = Mathf.RoundToInt(c.x * Size), cy = Mathf.RoundToInt(c.y * Size), reach = Mathf.CeilToInt(px) + 1;
            for (int y = cy - reach; y <= cy + reach; y++)
            {
                if (y < 0 || y >= Side) continue;
                for (int x = cx - reach; x <= cx + reach; x++)
                {
                    if (x < 0 || x >= Side) continue;
                    float d = new Vector2(x - c.x * Size, y - c.y * Size).magnitude / Mathf.Max(0.5f, px);
                    if (d >= 1f) continue;
                    int k = y * Side + x;
                    int a = Mathf.Min(255, s.Amount[k] + Mathf.RoundToInt(255f * amount * Mathf.Clamp01((1f - d) * 2.5f)));
                    if (a <= s.Amount[k]) continue;
                    s.Amount[k] = (byte)a;
                    if (s.Ours) { s.Px[k] = new Color32((byte)a, 255, 0, 255); s.Wet = true; continue; }   // the shader darkens it and dries it
                    // Darker with more blood, solid (not see-through) once there is any real amount.
                    Color col = Color.Lerp(Fresh, Soaked, a / 255f);
                    s.Px[k] = new Color32((byte)(col.r * 255), (byte)(col.g * 255), (byte)(col.b * 255), (byte)Mathf.Min(255, a * 4));
                }
            }
            if (!s.Dirty) { s.Dirty = true; dirty.Add(s); }
        }

        // Fresh blood loses its shine as it dries; the stain itself stays.
        static void Dry(Stain s, float now)
        {
            if (!s.Wet || now - s.DriedAt < 2f) return;
            byte step = (byte)Mathf.Clamp(Mathf.RoundToInt(255f * (now - s.DriedAt) / Settings.WetSeconds), 1, 255);
            s.DriedAt = now;
            bool any = false;
            for (int i = 0; i < s.Px.Length; i++)
            {
                byte g = s.Px[i].g;
                if (g == 0) continue;
                s.Px[i].g = (byte)Mathf.Max(0, g - step);
                any |= s.Px[i].g > 0;
            }
            s.Wet = any;
            if (!s.Dirty) { s.Dirty = true; dirty.Add(s); }
        }

        sealed class Later { public VRRig Rig; public Vector3 At; public float Radius, Amount, When; }
        static readonly List<Later> later = new List<Later>();

        // After the part is hidden (it is hidden in the same frame, after the pieces are made), so the stump's blood lands on what stays.
        public static void HitSoon(VRRig rig, Vector3 at, float radius, float amount) =>
            later.Add(new Later { Rig = rig, At = at, Radius = radius, Amount = amount, When = Time.time + 0.1f });

        // One texture upload a frame at most; the overlay is tinted by the light where the body is.
        public static void Tick()
        {
            for (int i = later.Count - 1; i >= 0; i--)
                if (Time.time >= later[i].When) { Hit(later[i].Rig, later[i].At, later[i].Radius, later[i].Amount); later.RemoveAt(i); }
            if (splashes.Count > 0 && Time.time >= splashes[0].When) { SplashNow(splashes[0].At, splashes[0].Amount); splashes.RemoveAt(0); }   // one a frame
            if (dirty.Count > 0)
            {
                Stain s = dirty[0];
                dirty.RemoveAt(0);
                s.Dirty = false;
                if (s.Tex != null) { s.Tex.SetPixels32(s.Px); s.Tex.Apply(false); }
            }
            Stain gone = null;
            foreach (var kv in stains)
            {
                Stain s = kv.Value;
                if (s.Body == null) { gone = s; continue; }   // a cleared dummy: its overlay went with it
                if (s.Ours) { Dry(s, Time.time); continue; }   // lit by the light probes in the shader
                if (Time.time - s.LitAt < 0.5f) continue;
                s.LitAt = Time.time;
                s.Mat.color = Blood.LightAt(s.Body.bounds.center);
            }
            for (int i = orphans.Count - 1; i >= 0; i--)
            {
                if (orphans[i].Ours) Dry(orphans[i], Time.time);
                if (Time.time - orphans[i].LitAt < 1f) continue;
                orphans[i].LitAt = Time.time;
                if (!UsedByPieces(orphans[i])) { Free(orphans[i]); orphans.RemoveAt(i); }
            }
            if (gone == null) return;
            foreach (var kv in stains) if (kv.Value == gone) { stains.Remove(kv.Key); break; }
            // A halved dummy's body goes 0.5 s after its halves appear, but the halves still draw its texture and material: destroying
            // them drew the halves' overlays magenta. Kept until no piece of it is left.
            if (UsedByPieces(gone)) orphans.Add(gone);
            else Free(gone);
        }

        static readonly List<Stain> orphans = new List<Stain>();   // bodies gone, their stains still drawn by their pieces

        static bool UsedByPieces(Stain s)
        {
            foreach (var p in pieces.Values) if (p.Of == s && p.Root != null) return true;
            return false;
        }

        static void Free(Stain s)
        {
            dirty.Remove(s);
            if (s.Tex != null) Object.Destroy(s.Tex);
            if (s.Mat != null) Object.Destroy(s.Mat);
            if (s.Baked != null) Object.Destroy(s.Baked);
        }

        static Stain Get(SkinnedMeshRenderer body)
        {
            Stain s;
            if (stains.TryGetValue(body, out s) && s.Overlay != null) return s;
            s = new Stain { Body = body, Baked = new Mesh() };
            s.Tex = new Texture2D(Side, Side, TextureFormat.RGBA32, false) { name = "MonkeRip stain", wrapMode = TextureWrapMode.Clamp };
            s.Tex.SetPixels32(s.Px);
            s.Tex.Apply(false);
            Shader sh = Shader.Find("Sprites/Default");
            s.Mat = Looks.NewSkin();
            s.Ours = s.Mat != null;
            if (s.Ours) s.Mat.SetTexture("_StainTex", s.Tex);
            else
            {
                s.Mat = new Material(sh) { name = "MonkeRip stain" };
                s.Mat.SetTexture("_MainTex", s.Tex);
            }
            s.Mat.SetTextureScale(s.Ours ? "_StainTex" : "_MainTex", Vector2.one / Span);
            s.Mat.renderQueue = 3000;   // after the fur, so it lies over it
            if (clear == null) { clear = new Material(sh) { name = "MonkeRip nothing" }; clear.color = new Color(0f, 0f, 0f, 0f); }

            var go = new GameObject("MonkeRip stains") { layer = body.gameObject.layer };
            go.transform.SetParent(body.transform.parent, false);
            go.transform.localPosition = body.transform.localPosition;
            go.transform.localRotation = body.transform.localRotation;
            go.transform.localScale = body.transform.localScale;
            var o = go.AddComponent<SkinnedMeshRenderer>();
            o.sharedMesh = body.sharedMesh;
            o.bones = body.bones;
            o.rootBone = body.rootBone;
            o.localBounds = body.localBounds;
            o.updateWhenOffscreen = body.updateWhenOffscreen;
            o.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            var mats = new Material[body.sharedMesh.subMeshCount];
            for (int i = 0; i < mats.Length; i++) mats[i] = i == 0 || s.Ours ? s.Mat : clear;   // fur, chest and ears (stock shaders: the fur only)
            o.sharedMaterials = mats;
            s.Overlay = o;
            stains[body] = s;
            return s;
        }

        static Layout LayoutOf(Mesh mesh)
        {
            Layout l;
            if (layouts.TryGetValue(mesh, out l)) return l;
            Vector3[] v = mesh.vertices;
            Vector2[] uv = mesh.uv;
            int[] t = SkinTriangles(mesh, Looks.Ready ? mesh.subMeshCount : 1);
            var near = new List<int>[v.Length];
            var sum = new float[v.Length];
            var count = new int[v.Length];
            var fur = new HashSet<int>();
            for (int i = 0; i + 2 < t.Length; i += 3)
                for (int e = 0; e < 3; e++)
                {
                    int a = t[i + e], b = t[i + (e + 1) % 3];
                    fur.Add(a);
                    if (near[a] == null) near[a] = new List<int>();
                    if (near[b] == null) near[b] = new List<int>();
                    near[a].Add(b); near[b].Add(a);
                    float metres = (v[a] - v[b]).magnitude;
                    if (metres < 1e-5f) continue;
                    float density = (uv[a] - uv[b]).magnitude / metres;
                    sum[a] += density; count[a]++; sum[b] += density; count[b]++;
                }
            var dens = new float[v.Length];
            for (int i = 0; i < v.Length; i++) { dens[i] = count[i] > 0 ? sum[i] / count[i] : 1f; if (near[i] == null) near[i] = new List<int>(); }
            l = new Layout { Fur = new List<int>(fur).ToArray(), Uv = uv, Density = dens, Near = near };
            layouts[mesh] = l;
            return l;
        }

        // The skin's triangles: the first `count` submeshes (fur, then chest and ears).
        static int[] SkinTriangles(Mesh mesh, int count)
        {
            var all = new List<int>();
            for (int s = 0; s < Mathf.Min(count, mesh.subMeshCount); s++) all.AddRange(mesh.GetTriangles(s));
            return all.ToArray();
        }

        // A torn piece keeps its body's texture layout, so it draws the same stain texture: stains go with it, and blood landing on it
        // paints the body's texture too.
        sealed class PieceStain
        {
            public Stain Of; public Mesh Mesh; public Transform Root; public Renderer Overlay; public int Skins;
            int[] fur;
            List<int>[] near;

            // Worked out when blood first lands on it, not when it is made: up to eight pieces come from one tear, all in its frame.
            public int[] Fur { get { if (fur == null) Find(); return fur; } }
            public List<int>[] Near { get { if (near == null) Find(); return near; } }

            void Find()
            {
                int[] t = SkinTriangles(Mesh, Skins);
                near = new List<int>[Mesh.vertexCount];
                var seen = new HashSet<int>();
                for (int i = 0; i + 2 < t.Length; i += 3)
                    for (int e = 0; e < 3; e++)
                    {
                        int a = t[i + e], b = t[i + (e + 1) % 3];
                        seen.Add(a);
                        (near[a] ?? (near[a] = new List<int>())).Add(b);
                        (near[b] ?? (near[b] = new List<int>())).Add(a);
                    }
                fur = new List<int>(seen).ToArray();
            }
        }
        static readonly Dictionary<GameObject, PieceStain> pieces = new Dictionary<GameObject, PieceStain>();

        public static void Share(VRRig rig, GameObject root, Mesh mesh)
        {
            if (rig == null || rig.mainSkin == null || root == null || mesh == null) return;
            var gone = new List<GameObject>();
            foreach (var kv in pieces) if (kv.Key == null) gone.Add(kv.Key);
            foreach (var g in gone) pieces.Remove(g);   // pieces cleared with hold Y
            Stain s = Get(rig.mainSkin);
            var go = new GameObject("MonkeRip stains") { layer = root.layer };
            go.transform.SetParent(root.transform, false);
            go.AddComponent<MeshFilter>().sharedMesh = mesh;   // the same mesh: a limp piece's moving skin is followed too
            var r = go.AddComponent<MeshRenderer>();
            var mats = new Material[mesh.subMeshCount];
            for (int i = 0; i < mats.Length; i++) mats[i] = i < mats.Length - 1 && (i == 0 || s.Ours) ? s.Mat : clear;   // never the cut cap (last)
            r.sharedMaterials = mats;
            r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            pieces[root] = new PieceStain { Of = s, Mesh = mesh, Root = root.transform, Overlay = r, Skins = s.Ours ? mesh.subMeshCount - 1 : 1 };
        }

        // The overlay that draws a body's blood and wounds (made on first use), and the shown skin point nearest `at` (world).
        public static Renderer Overlay(VRRig rig, Vector3 at, out Vector3 point, out Vector3 normal)
        {
            point = at; normal = Vector3.zero;
            if (rig == null || rig.mainSkin == null || rig.mainSkin.sharedMesh == null || !rig.mainSkin.sharedMesh.isReadable) return null;
            Stain s = Get(rig.mainSkin);
            Layout l = LayoutOf(s.Body.sharedMesh);
            if (Time.time - s.PosedAt > 0.15f) Pose(s, l);
            Vector3 local = Quaternion.Inverse(s.Body.transform.rotation) * (at - s.Body.transform.position);
            int best = -1;
            float bestD = float.MaxValue;
            foreach (int v in l.Fur)
            {
                if (!s.Shown[v]) continue;
                float d = (s.Pose[v] - local).sqrMagnitude;
                if (d < bestD) { bestD = d; best = v; }
            }
            if (best < 0 || bestD > 0.25f * 0.25f) return null;
            point = s.Body.transform.position + s.Body.transform.rotation * s.Pose[best];
            if (s.PoseNormals != null && best < s.PoseNormals.Length) normal = s.Body.transform.rotation * s.PoseNormals[best];
            return s.Overlay;
        }

        // The same for a torn piece, from any of its bodies.
        public static Renderer PieceOverlay(GameObject part, Vector3 at, out Vector3 point, out Vector3 normal)
        {
            point = at; normal = Vector3.zero;
            PieceStain p = PieceOf(part);
            if (p == null || p.Fur.Length == 0) return null;
            Vector3[] v = p.Mesh.vertices, n = p.Mesh.normals;
            Vector3 local = p.Root.InverseTransformPoint(at);
            int best = -1;
            float bestD = float.MaxValue;
            foreach (int i in p.Fur) { float d = (v[i] - local).sqrMagnitude; if (d < bestD) { bestD = d; best = i; } }
            if (best < 0 || bestD > 0.25f * 0.25f) return null;
            point = p.Root.TransformPoint(v[best]);
            if (best < n.Length) normal = p.Root.TransformDirection(n[best]);
            return p.Overlay;
        }

        public static Renderer OverlayOf(GameObject root)
        {
            PieceStain p;
            return root != null && pieces.TryGetValue(root, out p) ? p.Overlay : null;
        }

        // A link of a half sits under its own mesh's root; a stiff piece is its own root.
        static PieceStain PieceOf(GameObject part)
        {
            PieceStain p;
            if (part == null) return null;
            if (pieces.TryGetValue(part, out p)) return p;
            Transform up = part.transform.parent;
            return up != null && pieces.TryGetValue(up.gameObject, out p) ? p : null;
        }

        // A tear spatters every body near it on the side facing it, more the nearer (GILLA): you get bloody tearing someone apart.
        // strength: a limb 0.9, a head 1.2, a body 1.6. Painted a moment later, off the tear's own crowded frame (it cost it 6 ms).
        public static void Splash(Vector3 at, float strength) => splashes.Add(new Later { At = at, Amount = strength, When = Time.time + 0.05f });

        static readonly List<Later> splashes = new List<Later>();

        static void SplashNow(Vector3 at, float strength)
        {
            var watch = System.Diagnostics.Stopwatch.StartNew();
            float reach = Settings.SplashReach * Mathf.Sqrt(strength);
            var rigs = new List<VRRig>();
            if (ArmUtilities.LocalRig != null) rigs.Add(ArmUtilities.LocalRig);
            foreach (VRRig rig in VRRigCache.ActiveRigs) if (rig != null && !rig.isOfflineVRRig) rigs.Add(rig);
            foreach (int actor in Dummies.Actors) { VRRig d = ArmUtilities.RigOf(actor); if (d != null) rigs.Add(d); }
            int painted = 0;
            foreach (VRRig rig in rigs)
            {
                if (rig.mainSkin == null || rig.mainSkin.sharedMesh == null || !rig.mainSkin.sharedMesh.isReadable || !rig.mainSkin.enabled) continue;
                float d = Vector3.Distance(rig.mainSkin.bounds.center, at);
                if (d > reach) continue;
                Stain s = Get(rig.mainSkin);
                Layout l = LayoutOf(s.Body.sharedMesh);
                if (l.Fur.Length == 0) continue;
                if (Time.time - s.PosedAt > 0.15f) Pose(s, l);
                if (s.PoseNormals == null) continue;
                Quaternion turn = s.Body.transform.rotation;
                Vector3 local = Quaternion.Inverse(turn) * (at - s.Body.transform.position);
                int drops = Mathf.RoundToInt(Settings.SplashDrops * strength * (1f - d / reach));
                float k = ArmUtilities.Scale(rig);
                for (int i = 0; i < drops; i++)
                {
                    // The best of a few random shown spots, by how squarely it faces the tear and how near it is.
                    int best = -1; float bestW = 0f;
                    for (int tries = 0; tries < 24; tries++)
                    {
                        int v = l.Fur[Random.Range(0, l.Fur.Length)];
                        if (!s.Shown[v]) continue;
                        Vector3 to = local - s.Pose[v];
                        float facing = Vector3.Dot(s.PoseNormals[v].normalized, to.normalized);
                        if (facing <= 0.05f) continue;
                        float w = facing / (to.sqrMagnitude + 0.03f) * Random.value;
                        if (w > bestW) { bestW = w; best = v; }
                    }
                    if (best < 0) continue;
                    float big = Random.value;   // GILLA: 10 % large, 32 % medium, 58 % small
                    float r = (big < 0.1f ? Random.Range(0.016f, 0.028f) : big < 0.42f ? Random.Range(0.0095f, 0.015f) : Random.Range(0.0062f, 0.0095f)) * k;
                    PaintAt(s, l, best, r, Random.Range(0.35f, 0.8f));
                    painted++;
                }
            }
            if (painted > 0) LogManager.Info("splash of " + strength.ToString("F1") + ": " + painted + " spatters on " + rigs.Count + " bodies near, " + watch.Elapsed.TotalMilliseconds.ToString("F1") + " ms");
        }

        // Blood on a torn piece (part: any of its bodies; its piece root is found from it).
        public static void HitPiece(GameObject part, Vector3 at, float radius, float amount)
        {
            if (part == null) return;
            // The mesh this body sits under first (a half's arm or head is its own mesh), else its piece's.
            PieceStain p = PieceOf(part);
            PieceLife life = p == null ? part.GetComponent<PieceLife>() ?? part.GetComponentInParent<PieceLife>() : null;
            if (p == null && (life == null || !pieces.TryGetValue(life.gameObject, out p))) return;
            if (p.Of.Tex == null || p.Fur.Length == 0) return;
            Vector3[] v = p.Mesh.vertices;
            Vector2[] uv = p.Mesh.uv;
            Vector3 local = p.Root.InverseTransformPoint(at);
            int best = -1;
            float bestD = float.MaxValue;
            foreach (int i in p.Fur) { float d = (v[i] - local).sqrMagnitude; if (d < bestD) { bestD = d; best = i; } }
            if (best < 0 || bestD > 0.25f * 0.25f) return;
            float sum = 0f; int count = 0;
            Vector2 down = Vector2.zero;
            float lowest = float.MaxValue;
            foreach (int n in p.Near[best])
            {
                float metres = (v[n] - v[best]).magnitude;
                if (metres > 1e-4f) { sum += (uv[n] - uv[best]).magnitude / metres; count++; }
                float y = p.Root.TransformPoint(v[n]).y;
                if (y < lowest && (uv[n] - uv[best]).sqrMagnitude > 1e-10f) { lowest = y; down = (uv[n] - uv[best]).normalized; }
            }
            Brush(p.Of, uv[best], radius * (count > 0 ? sum / count : 1f), down, amount);
        }

        // A regrown part comes back clean: every texel of its triangles is wiped.
        public static void CleanPart(VRRig rig, Part part)
        {
            Stain s;
            if (rig == null || rig.mainSkin == null || !stains.TryGetValue(rig.mainSkin, out s)) return;
            Mesh mesh = s.Body.sharedMesh;
            Transform[] bones = s.Body.bones;
            BoneWeight[] w = mesh.boneWeights;
            Vector2[] uv = mesh.uv;
            int[] t = SkinTriangles(mesh, s.Ours ? mesh.subMeshCount : 1);
            for (int i = 0; i + 2 < t.Length; i += 3)
            {
                int bone = ArmUtilities.Heaviest(w[t[i]]);
                if (bone < 0 || bone >= bones.Length || bones[bone] == null || !InPart(bones[bone].name, part)) continue;
                Wipe(s, uv[t[i]], uv[t[i + 1]], uv[t[i + 2]]);
            }
            if (!s.Dirty) { s.Dirty = true; dirty.Add(s); }
        }

        static bool InPart(string bone, Part part)
        {
            if (part == Part.Head) return bone.StartsWith("head");
            if (part == Part.Body) return false;
            bool side = bone.Contains(BodyState.IsLeft(part) ? ".L" : ".R");
            if (!side || bone.StartsWith("shoulder")) return false;
            return !BodyState.IsForearm(part) || !bone.StartsWith("upper_arm");
        }

        static void Wipe(Stain s, Vector2 a, Vector2 b, Vector2 c)
        {
            int x0 = Mathf.Max(0, (int)(Mathf.Min(a.x, Mathf.Min(b.x, c.x)) * Size) - 1), x1 = Mathf.Min(Side - 1, (int)(Mathf.Max(a.x, Mathf.Max(b.x, c.x)) * Size) + 1);
            int y0 = Mathf.Max(0, (int)(Mathf.Min(a.y, Mathf.Min(b.y, c.y)) * Size) - 1), y1 = Mathf.Min(Side - 1, (int)(Mathf.Max(a.y, Mathf.Max(b.y, c.y)) * Size) + 1);
            for (int y = y0; y <= y1; y++)
                for (int x = x0; x <= x1; x++)
                {
                    var q = new Vector2((x + 0.5f) / Size, (y + 0.5f) / Size);
                    float d1 = (b.x - a.x) * (q.y - a.y) - (b.y - a.y) * (q.x - a.x), d2 = (c.x - b.x) * (q.y - b.y) - (c.y - b.y) * (q.x - b.x), d3 = (a.x - c.x) * (q.y - c.y) - (a.y - c.y) * (q.x - c.x);
                    const float slack = 1.5f / Size / Size;   // a texel's width round the edge, so no stained rim is left
                    if ((d1 < -slack || d2 < -slack || d3 < -slack) && (d1 > slack || d2 > slack || d3 > slack)) continue;
                    s.Amount[y * Side + x] = 0;
                    s.Px[y * Side + x] = default(Color32);
                }
        }

        // A whole body clean (a respawn, leaving the room, hold Y for a dummy).
        public static void Clean(VRRig rig)
        {
            Stain s;
            if (rig == null || rig.mainSkin == null || !stains.TryGetValue(rig.mainSkin, out s)) return;
            System.Array.Clear(s.Amount, 0, s.Amount.Length);
            System.Array.Clear(s.Px, 0, s.Px.Length);
            if (!s.Dirty) { s.Dirty = true; dirty.Add(s); }
        }

        public static void ClearAll()
        {
            foreach (var kv in stains)
            {
                if (kv.Value.Overlay != null) Object.Destroy(kv.Value.Overlay.gameObject);
                if (kv.Value.Tex != null) Object.Destroy(kv.Value.Tex);
                if (kv.Value.Mat != null) Object.Destroy(kv.Value.Mat);
                if (kv.Value.Baked != null) Object.Destroy(kv.Value.Baked);
            }
            foreach (var o in orphans) Free(o);
            orphans.Clear();
            foreach (var p in pieces.Values) if (p.Overlay != null) Object.Destroy(p.Overlay.gameObject);   // their materials go just above
            stains.Clear();
            dirty.Clear();
            pieces.Clear();
            later.Clear();
            splashes.Clear();
        }
    }
}

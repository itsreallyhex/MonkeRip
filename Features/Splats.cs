using UnityEngine;
using UnityEngine.Rendering;

namespace MonkeRip
{
    // Blood on the world: one mesh of Max quads reused in a ring, so one draw call however many (GILLA). A splat lies on the surface
    // a drop hit, stretched the way the blood was going, and only where all four corners touch the surface; pools grow under stumps
    // and halves. Each fades out after SplatLife seconds.
    public static class Splats
    {
        const int Max = 256, Shapes = 16, Sheet = 256, Cell = Sheet / 4;
        const float Lift = 0.002f;   // off the surface, so it never flickers into it

        static GameObject go;
        static Mesh mesh;
        static readonly Vector3[] v = new Vector3[Max * 4], at = new Vector3[Max], normal = new Vector3[Max], along = new Vector3[Max];
        static readonly Vector2[] uv = new Vector2[Max * 4], level = new Vector2[Max * 4];   // level: how lit that spot is, for the wet shine
        static readonly Vector3[] normals = new Vector3[Max * 4];
        static bool lit;
        static readonly Color32[] colour = new Color32[Max * 4];
        static readonly Color32[] tint = new Color32[Max];
        static readonly float[] born = new float[Max], size = new float[Max], stretch = new float[Max], grow = new float[Max];
        static int next, walk, frameStart, madeThisFrame;
        static bool dirty;
        static float nextFade;

        // A drop landing: `velocity` its speed at the surface (a grazing drop leaves a longer streak).
        public static void Drop(Vector3 point, Vector3 surface, Vector3 velocity, float scale)
        {
            if (!Ready()) return;
            if (Time.frameCount != frameStart) { frameStart = Time.frameCount; madeThisFrame = 0; }
            if (madeThisFrame >= Settings.SplatsPerFrame) return;
            Vector3 flow = Vector3.ProjectOnPlane(velocity, surface);
            float speed = velocity.magnitude, grazing = speed > 1e-3f ? flow.magnitude / speed : 0f;
            float s = Random.Range(Settings.SplatMin, Settings.SplatMax) * scale * Mathf.Lerp(0.8f, 1.3f, Mathf.Clamp01(speed / 6f));
            float len = Mathf.Lerp(1f, Settings.SplatStreak, grazing * grazing * grazing);   // longer only at really grazing angles
            if (Place(point, surface, flow, s, len, 0f)) madeThisFrame++;
        }

        // A pool spreading where something bleeds onto the floor below `from`.
        public static void Pool(Vector3 from, float radius, float seconds)
        {
            if (!Ready()) return;
            RaycastHit hit;
            if (!Physics.Raycast(from + Vector3.up * 0.05f, Vector3.down, out hit, 1.5f, walk, QueryTriggerInteraction.Ignore)) return;
            Place(hit.point, hit.normal, Random.onUnitSphere, radius, Random.Range(1f, 1.3f), seconds);
        }

        // Fits it on the surface: all four corners must touch, else smaller (55 %) up to twice, else nothing.
        static bool Place(Vector3 point, Vector3 surface, Vector3 flow, float s, float len, float growSeconds)
        {
            Vector3 n = surface.normalized;
            Vector3 right = Vector3.ProjectOnPlane(flow.sqrMagnitude > 1e-6f ? flow : Random.onUnitSphere, n).normalized;
            if (right.sqrMagnitude < 0.5f) right = Vector3.ProjectOnPlane(Vector3.right, n).normalized;
            for (int tries = 0; tries < 3; tries++, s *= 0.55f)
            {
                if (growSeconds <= 0f && !Corners(point, n, right, s * len, s)) continue;
                int i = next;
                next = (next + 1) % Max;
                at[i] = point + n * Lift; normal[i] = n; along[i] = right; size[i] = s; stretch[i] = len;
                born[i] = Time.time; grow[i] = growSeconds;
                // Dark and wet: a lit material puts the scene's highlights on it; unlit, it is shaded by the light probes instead.
                // Lit, reflections of the room lift the colour a lot (0.3 red read pink): start near black-red.
                // Sprites/Default shows vertex colours lighter than their values (0.3 red read crimson): start dark.
                Color c = Color.Lerp(new Color(0.1f, 0.004f, 0.007f), new Color(0.19f, 0.01f, 0.014f), Random.value);
                Color light = Blood.LightAt(point);
                if (!lit) c *= light;
                tint[i] = new Color(c.r, c.g, c.b, 0.95f);
                for (int k = 0; k < 4; k++) { normals[i * 4 + k] = n; level[i * 4 + k] = new Vector2(light.r, 0f); }
                int shape = Random.Range(0, Shapes);
                Vector2 o = new Vector2(shape % 4, shape / 4) * 0.25f;
                uv[i * 4] = o; uv[i * 4 + 1] = o + new Vector2(0.25f, 0f); uv[i * 4 + 2] = o + new Vector2(0.25f, 0.25f); uv[i * 4 + 3] = o + new Vector2(0f, 0.25f);
                Shape(i, growSeconds > 0f ? 0.05f : 1f);
                for (int k = 0; k < 4; k++) colour[i * 4 + k] = tint[i];
                dirty = true;
                return true;
            }
            return false;
        }

        static bool Corners(Vector3 p, Vector3 n, Vector3 right, float a, float b)
        {
            Vector3 fwd = Vector3.Cross(n, right);
            for (int k = 0; k < 4; k++)
            {
                Vector3 c = p + right * (k == 0 || k == 3 ? -a : a) + fwd * (k < 2 ? -b : b);
                if (!Physics.Raycast(c + n * 0.02f, -n, 0.045f, walk, QueryTriggerInteraction.Ignore)) return false;
            }
            return true;
        }

        // The quad's corners at `amount` of its full size.
        static void Shape(int i, float amount)
        {
            Vector3 right = along[i] * (size[i] * stretch[i] * amount), fwd = Vector3.Cross(normal[i], along[i]) * (size[i] * amount);
            v[i * 4] = at[i] - right - fwd; v[i * 4 + 1] = at[i] + right - fwd; v[i * 4 + 2] = at[i] + right + fwd; v[i * 4 + 3] = at[i] - right + fwd;
        }

        // Pools grow; every splat fades over its last SplatFade seconds; one upload a frame at most.
        public static void Tick()
        {
            if (go == null) return;
            float now = Time.time;
            for (int i = 0; i < Max; i++)
            {
                if (grow[i] <= 0f || born[i] <= 0f) continue;
                float t = Mathf.Clamp01((now - born[i]) / grow[i]);
                Shape(i, Mathf.Lerp(0.05f, 1f, 1f - (1f - t) * (1f - t)));   // fast at first, then slower
                if (t >= 1f) grow[i] = 0f;
                dirty = true;
            }
            if (now >= nextFade)
            {
                nextFade = now + 0.25f;
                for (int i = 0; i < Max; i++)
                {
                    if (born[i] <= 0f) continue;
                    float left = Settings.SplatLife - (now - born[i]);
                    byte a = (byte)(tint[i].a * Mathf.Clamp01(left / Settings.SplatFade));
                    if (left <= 0f) { born[i] = 0f; for (int k = 0; k < 4; k++) v[i * 4 + k] = Vector3.zero; dirty = true; continue; }
                    if (colour[i * 4].a == a) continue;
                    for (int k = 0; k < 4; k++) colour[i * 4 + k].a = a;
                    dirty = true;
                }
            }
            if (!dirty) return;
            dirty = false;
            mesh.vertices = v;
            mesh.normals = normals;
            mesh.colors32 = colour;
            mesh.uv = uv;
            mesh.uv2 = level;
            mesh.RecalculateBounds();
        }

        public static void Warm() => Ready();

        static bool Ready()
        {
            if (go != null) return true;
            walk = GorillaLocomotion.GTPlayer.hasInstance ? GorillaLocomotion.GTPlayer.Instance.locomotionEnabledLayers.value : 1;
            go = new GameObject("MonkeRip splats");
            Object.DontDestroyOnLoad(go);
            mesh = new Mesh { name = "MonkeRip splats" };
            mesh.MarkDynamic();
            var tris = new int[Max * 6];
            for (int i = 0; i < Max; i++)
            {
                tris[i * 6] = i * 4; tris[i * 6 + 1] = i * 4 + 2; tris[i * 6 + 2] = i * 4 + 1;
                tris[i * 6 + 3] = i * 4; tris[i * 6 + 4] = i * 4 + 3; tris[i * 6 + 5] = i * 4 + 2;
            }
            mesh.vertices = v; mesh.uv = uv; mesh.colors32 = colour;
            mesh.triangles = tris;
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            var r = go.AddComponent<MeshRenderer>();
            r.sharedMaterial = Material();
            r.shadowCastingMode = ShadowCastingMode.Off;
            r.receiveShadows = false;
            return true;
        }

        static Material Material()
        {
            lit = false;
            if (Looks.Splat != null)
            {
                var ours = new Material(Looks.Splat) { name = "MonkeRip splat" };
                ours.SetTexture("_MainTex", SheetTexture());
                LogManager.Info("splat shader: " + ours.shader.name);
                return ours;
            }
            // The URP particle shaders ignored this mesh's vertex colours (near-black splats drew pink), so a shader
            // made to multiply by vertex colour first.
            Shader sh = Shader.Find("Sprites/Default");
            if (sh == null) sh = Shader.Find("Universal Render Pipeline/Particles/Unlit") ?? Pieces.FleshMaterial.shader;
            var m = new Material(sh) { name = "MonkeRip splat" };
            Texture2D sheet = SheetTexture();
            m.SetTexture("_BaseMap", sheet);
            m.SetTexture("_MainTex", sheet);
            m.SetColor("_BaseColor", Color.white);
            m.SetColor("_Color", Color.white);
            LogManager.Info("splat shader: " + sh.name);
            m.SetFloat("_Surface", 1f);
            m.SetFloat("_Blend", 0f);
            m.SetFloat("_Cull", 0f);   // seen from either side
            m.SetInt("_SrcBlend", (int)BlendMode.SrcAlpha);
            m.SetInt("_DstBlend", (int)BlendMode.OneMinusSrcAlpha);
            m.SetInt("_ZWrite", 0);
            m.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
            m.renderQueue = (int)RenderQueue.Transparent - 10;   // under the flying mist
            return m;
        }

        // 16 blood shapes on one 4x4 sheet: a lumpy main blot, a few satellite drops, darker towards the rim as blood dries there.
        static Texture2D SheetTexture()
        {
            var px = new Color32[Sheet * Sheet];
            var rng = new System.Random(1234);
            for (int s = 0; s < Shapes; s++)
            {
                int ox = (s % 4) * Cell, oy = (s / 4) * Cell;
                float r0 = 0.26f + (float)rng.NextDouble() * 0.08f;
                var waves = new float[3];
                for (int w = 0; w < waves.Length; w++) waves[w] = (float)rng.NextDouble() * 6.283f;
                int sats = 3 + rng.Next(6);
                var satAt = new Vector2[sats];
                var satR = new float[sats];
                for (int k = 0; k < sats; k++)
                {
                    float ang = (float)rng.NextDouble() * 6.283f, dist = r0 + 0.05f + (float)rng.NextDouble() * 0.14f;
                    satAt[k] = new Vector2(Mathf.Cos(ang), Mathf.Sin(ang)) * dist;
                    satR[k] = 0.015f + (float)rng.NextDouble() * 0.04f;
                }
                for (int y = 0; y < Cell; y++)
                    for (int x = 0; x < Cell; x++)
                    {
                        var p = new Vector2((x + 0.5f) / Cell - 0.5f, (y + 0.5f) / Cell - 0.5f);
                        float ang = Mathf.Atan2(p.y, p.x);
                        float edge = r0 * (1f + 0.12f * Mathf.Sin(3 * ang + waves[0]) + 0.08f * Mathf.Sin(5 * ang + waves[1]) + 0.05f * Mathf.Sin(9 * ang + waves[2]));
                        float inside = (edge - p.magnitude) / edge;   // 1 at the middle, 0 at the rim
                        for (int k = 0; k < sats; k++) inside = Mathf.Max(inside, (satR[k] - (p - satAt[k]).magnitude) / satR[k] * 0.6f);
                        float a = Mathf.Clamp01(inside * 12f);
                        byte g = (byte)(255 * Mathf.Lerp(0.82f, 1f, Mathf.Clamp01(inside * 6f)));   // a faint, thin dried rim (a strong one tiled into scales)
                        px[(oy + y) * Sheet + ox + x] = new Color32(g, g, g, (byte)(255 * a));
                    }
            }
            var t = new Texture2D(Sheet, Sheet, TextureFormat.RGBA32, true) { name = "MonkeRip splats", wrapMode = TextureWrapMode.Clamp };
            t.SetPixels32(px);
            t.Apply(true);
            return t;
        }

        public static void Clear()
        {
            if (go != null) Object.Destroy(go);
            go = null;
            for (int i = 0; i < Max; i++) { born[i] = 0f; grow[i] = 0f; }
            System.Array.Clear(v, 0, v.Length);
        }
    }

    // On the drops' particle system: each drop that hits the world leaves a splat there.
    public sealed class DropHits : MonoBehaviour
    {
        ParticleSystem system;
        readonly System.Collections.Generic.List<ParticleCollisionEvent> events = new System.Collections.Generic.List<ParticleCollisionEvent>();

        void Awake() => system = GetComponent<ParticleSystem>();

        // On a dummy or a torn piece it stains the fur; on the world it splats.
        void OnParticleCollision(GameObject other)
        {
            int n = system.GetCollisionEvents(other, events);
            Rigidbody body = other.GetComponent<Rigidbody>() ?? other.GetComponentInParent<Rigidbody>();
            Impact mark = body != null ? body.GetComponent<Impact>() : null;
            for (int i = 0; i < n; i++)
            {
                if (mark == null) Splats.Drop(events[i].intersection, events[i].normal, events[i].velocity, 1f);
                else if (mark.Piece == null) Stains.Hit(ArmUtilities.RigOf(mark.Actor), events[i].intersection, Random.Range(0.01f, 0.025f), Settings.DropStain);
                else Stains.HitPiece(mark.gameObject, events[i].intersection, Random.Range(0.01f, 0.025f), Settings.DropStain);
            }
        }
    }
}

using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace MonkeRip
{
    // Blood is its own system: "spray here, this way, this hard" (tearing, punches and slams call it; a bullet or a blast would
    // too). Code-made particle systems fed directly, on one shared budget (GILLA's numbers). Every modded screen makes its own
    // from the state change, so nothing is sent.
    public static class Blood
    {
        static readonly Color Dark = new Color(0.31f, 0.02f, 0.03f), Bright = new Color(0.61f, 0.09f, 0.08f);

        // Something that keeps bleeding: a stump or a torn end, moving with `On`. Beats are heartbeat sprays, each weaker;
        // after them it drips until DripUntil.
        sealed class Source
        {
            public Transform On; public Vector3 Local, LocalDir; public float Scale;
            public float Start, Seconds, Strength, NextDrip, DripUntil; public int Beats, Done;
        }

        static GameObject holder;
        static ParticleSystem drops, mist, chunks, chips;
        static readonly List<Source> sources = new List<Source>();
        static float used, drained;
        static int walk;
        static readonly Vector3[] up = { Vector3.up };
        static readonly Color[] lit = new Color[1];

        // A spray of drops (and mist, while the budget allows): a wide cone round `dir`, strength 1 = a torn limb's first gush.
        public static void Spray(Vector3 at, Vector3 dir, float strength, float scale)
        {
            if (!Ready() || strength <= 0f) return;
            int n = Allow(Mathf.RoundToInt(Settings.SprayDrops * strength));
            Color light = LightAt(at);
            Vector3 d = dir.sqrMagnitude > 1e-6f ? dir.normalized : Vector3.up;
            var p = new ParticleSystem.EmitParams();
            for (int i = 0; i < n; i++)
            {
                p.position = at + Random.insideUnitSphere * (0.015f * scale);
                p.velocity = Cone(d, Settings.SprayCone) * (Mathf.Lerp(Settings.SpraySlow, Settings.SprayFast, Mathf.Pow(Random.value, 1.6f)) * scale * Mathf.Sqrt(strength));
                float big = Random.value;   // GILLA: 10 % large, 32 % medium, 58 % small
                p.startSize = (big < 0.1f ? Random.Range(0.02f, 0.03f) : big < 0.42f ? Random.Range(0.011f, 0.018f) : Random.Range(0.005f, 0.01f)) * scale;
                p.startLifetime = Random.Range(1.6f, 2.6f);
                p.startColor = Tint(light);
                drops.Emit(p, 1);
            }
            if (!Rich) return;
            int m = Mathf.RoundToInt(n * 0.6f);
            for (int i = 0; i < m; i++)
            {
                p.position = at;
                p.velocity = Cone(d, Settings.SprayCone * 0.4f) * (Random.Range(3f, 9f) * scale);
                p.startSize = Random.Range(0.003f, 0.007f) * scale;
                p.startLifetime = Random.Range(0.3f, 0.8f);
                Color c = Tint(light); c.a = 0.55f;
                p.startColor = c;
                mist.Emit(p, 1);
            }
        }

        // A punch or a slam: a short burst along the wound's outward direction, with flesh chunks and a few bone chips.
        public static void Burst(Vector3 at, Vector3 outward, float strength, float scale)
        {
            Spray(at, outward, Settings.BurstStrength * strength, scale);
            Sounds.Play(Sounds.Kind.Splat, at, Mathf.Clamp01(0.6f * strength), 0.9f, 1.1f);
            if (!Rich) return;
            Color light = LightAt(at);
            var p = new ParticleSystem.EmitParams();
            Vector3 d = outward.sqrMagnitude > 1e-6f ? outward.normalized : Vector3.up;
            for (int i = 0; i < Settings.BurstChunks; i++)
            {
                p.position = at;
                p.velocity = Cone(d, 70f) * (Random.Range(1.2f, 4.2f) * scale);
                p.startSize = Random.Range(0.009f, 0.028f) * scale;
                p.startLifetime = Random.Range(2.5f, 4f);
                p.rotation3D = Random.insideUnitSphere * 180f;
                p.angularVelocity3D = Random.insideUnitSphere * 400f;
                p.startColor = Color.Lerp(Dark, Bright, Random.value * 0.6f) * light;
                chunks.Emit(p, 1);
            }
            for (int i = 0; i < Settings.BurstChips; i++)
            {
                p.position = at;
                p.velocity = Cone(d, 60f) * (Random.Range(1.5f, 4f) * scale);
                p.startSize = Random.Range(0.004f, 0.009f) * scale;
                p.startLifetime = Random.Range(2.5f, 4f);
                p.rotation3D = Random.insideUnitSphere * 180f;
                p.angularVelocity3D = Random.insideUnitSphere * 600f;
                p.startColor = new Color(0.86f, 0.82f, 0.74f) * light;
                chips.Emit(p, 1);
            }
        }

        // A part just came off: the first gush and the heartbeat sprays from the stump and from the torn piece (a body cut from
        // both faces), then drips. The stump moves with the joint's parent: the joint itself is scaled away.
        public static void Torn(VRRig rig, Part part, GameObject[] pieces)
        {
            if (rig == null || !Ready()) return;
            float k = ArmUtilities.Scale(rig);
            Vector3 centre = rig.mainSkin != null ? rig.mainSkin.bounds.center : rig.transform.position;
            if (part == Part.Body)
            {
                if (pieces == null || pieces.Length < 2) return;
                Vector3 a = pieces[0].GetComponent<Collider>().bounds.center, b = pieces[1].GetComponent<Collider>().bounds.center;
                Vector3 cut = (a + b) * 0.5f, n = (a - b).normalized;
                Spray(cut, n, 1.2f, k);
                Spray(cut, -n, 1.2f, k);
                Bleed(pieces[0].transform, cut, -n, k, Settings.PieceSeconds, Settings.PieceBeats, 0.8f, Settings.PieceSeconds + 6f);
                Bleed(pieces[1].transform, cut, n, k, Settings.PieceSeconds, Settings.PieceBeats, 0.8f, Settings.PieceSeconds + 6f);
                Splats.Pool(a, Settings.PoolHalf * k, Settings.PoolSeconds);
                Splats.Pool(b, Settings.PoolHalf * k, Settings.PoolSeconds);
                Stains.HitPiece(pieces[0], cut, Settings.StumpStain * 1.4f * k, 1f);   // the fur round each cut soaked
                Stains.HitPiece(pieces[1], cut, Settings.StumpStain * 1.4f * k, 1f);
                Stains.Splash(cut, 1.6f);
                Sounds.Play(Sounds.Kind.Gush, cut, 1f, 0.85f, 1f, true);
                return;
            }
            Transform joint = ArmUtilities.TearBone(rig, part);
            Vector3 at = part == Part.Head ? ArmUtilities.Neck(rig) : joint != null ? joint.position : centre;
            Vector3 outward = (at - centre).normalized + Vector3.up * 0.6f;
            if (part == Part.Head) outward = rig.transform.up;
            Spray(at, outward, 1f, k);
            Stains.HitSoon(rig, at, Settings.StumpStain * k, 1f);   // soaked round the stump
            Transform stumpOn = joint != null && joint.parent != null ? joint.parent : rig.transform;
            Bleed(stumpOn, at, outward, k, Settings.StumpSeconds, Settings.StumpBeats, 0.9f, Settings.StumpSeconds + Settings.StumpDrips);
            Splats.Pool(at, Settings.PoolStump * k, Settings.PoolSeconds);
            if (pieces != null && pieces.Length > 0 && pieces[0] != null)
            {
                Stains.HitPiece(pieces[0], at, Settings.StumpStain * k, 1f);   // the torn end soaked too
                Vector3 pieceMid = pieces[pieces.Length - 1].transform.position;
                Bleed(pieces[0].transform, at, (at - pieceMid).normalized, k, Settings.PieceSeconds, Settings.PieceBeats, 0.6f, Settings.PieceSeconds + 4f);
            }
            Stains.Splash(at, part == Part.Head ? 1.2f : 0.9f);
            Sounds.Play(Sounds.Kind.Gush, at, 0.9f, 0.9f, 1.08f, true);
        }

        // An arm or head torn off a loose half: both new ends bleed, as from a body.
        public static void TornLoose(Transform stump, Transform piece, Vector3 at, Vector3 outOfStump, float k)
        {
            if (!Ready()) return;
            Spray(at, outOfStump + Vector3.up * 0.4f, 0.8f, k);
            Bleed(stump, at, outOfStump, k, Settings.PieceSeconds, Settings.PieceBeats, 0.7f, Settings.PieceSeconds + 8f);
            Bleed(piece, at, -outOfStump, k, Settings.PieceSeconds, Settings.PieceBeats, 0.6f, Settings.PieceSeconds + 4f);
            Splats.Pool(at, Settings.PoolStump * k, Settings.PoolSeconds);
            Stains.HitPiece(stump.gameObject, at, Settings.StumpStain * k, 1f);
            Stains.HitPiece(piece.gameObject, at, Settings.StumpStain * k, 1f);
            Stains.Splash(at, 0.9f);
            Sounds.Play(Sounds.Kind.Gush, at, 0.8f, 0.9f, 1.08f, true);
        }

        static void Bleed(Transform on, Vector3 at, Vector3 dir, float scale, float seconds, int beats, float strength, float dripUntil)
        {
            if (on == null) return;
            float now = Time.time;
            sources.Add(new Source
            {
                On = on, Local = on.InverseTransformPoint(at), LocalDir = on.InverseTransformDirection(dir.normalized), Scale = scale,
                Start = now, Seconds = seconds, Beats = beats, Strength = strength, NextDrip = now + seconds, DripUntil = now + dripUntil
            });
        }

        // Heartbeats on time, then drips; a source whose body is gone stops.
        public static void Tick()
        {
            if (sources.Count == 0) return;
            float now = Time.time;
            for (int i = sources.Count - 1; i >= 0; i--)
            {
                Source s = sources[i];
                if (s.On == null || now > s.DripUntil) { sources.RemoveAt(i); continue; }
                Vector3 at = s.On.TransformPoint(s.Local), dir = s.On.TransformDirection(s.LocalDir);
                // Beat k lands at (k+1)/beats of the time, each 0.78 of the last (GILLA); aimed up and outward.
                while (s.Done < s.Beats && now - s.Start >= s.Seconds * (s.Done + 1) / s.Beats)
                {
                    Spray(at, dir + Vector3.up * 0.5f, s.Strength * Mathf.Pow(Settings.BeatFade, s.Done + 1), s.Scale);
                    s.Done++;
                }
                if (now >= s.NextDrip && s.Done >= s.Beats)
                {
                    s.NextDrip = now + Random.Range(0.25f, 0.8f);
                    Drip(at, s.Scale);
                }
            }
        }

        static void Drip(Vector3 at, float scale)
        {
            if (Allow(1) == 0) return;
            var p = new ParticleSystem.EmitParams
            {
                position = at + Random.insideUnitSphere * (0.02f * scale),
                velocity = Random.insideUnitSphere * 0.15f,
                startSize = Random.Range(0.008f, 0.014f) * scale,
                startLifetime = 2.5f,
                startColor = Tint(LightAt(at))
            };
            drops.Emit(p, 1);
        }

        // The shared budget refills over BudgetRefill seconds; each spray gets at least 12 % of what it asks, at most SprayMax.
        static int Allow(int ask)
        {
            float now = Time.time;
            used = Mathf.Max(0f, used - Settings.BloodBudget * (now - drained) / Settings.BudgetRefill);
            drained = now;
            int give = Mathf.Min(Settings.SprayMax, Mathf.Max(Mathf.CeilToInt(ask * 0.12f), Mathf.Min(ask, Mathf.FloorToInt(Settings.BloodBudget - used))));
            used += give;
            return give;
        }

        // Mist and chunks only while over 35 % of the budget is free.
        static bool Rich => used < Settings.BloodBudget * 0.65f;

        static Vector3 Cone(Vector3 dir, float degrees)
        {
            Vector3 side = Vector3.Cross(dir, Mathf.Abs(dir.y) < 0.9f ? Vector3.up : Vector3.right).normalized, other = Vector3.Cross(dir, side);
            Vector2 r = Random.insideUnitCircle * Mathf.Tan(degrees * 0.5f * Mathf.Deg2Rad);
            return (dir + side * r.x + other * r.y).normalized;
        }

        static Color32 Tint(Color light)
        {
            Color c = Color.Lerp(Dark, Bright, Random.value) * light;
            c.a = 1f;
            return c;
        }

        // How lit that spot is (the light probes there, from above), so blood is not brighter than the fur in a dark corner.
        public static Color LightAt(Vector3 at)
        {
            SphericalHarmonicsL2 sh;
            LightProbes.GetInterpolatedProbe(at, null, out sh);
            sh.Evaluate(up, lit);
            float v = Mathf.Clamp((lit[0].r + lit[0].g + lit[0].b) / 3f, 0.05f, 1f);   // never brighter than its own colour
            return new Color(v * 0.8f + 0.03f, v * 0.8f + 0.03f, v * 0.8f + 0.03f, 1f);
        }

        // Made at start-up, not at the first tear: setting it up took about 45 ms of one frame.
        public static void Warm() { Ready(); Splats.Warm(); }

        static bool Ready()
        {
            if (holder != null) return true;
            walk = GorillaLocomotion.GTPlayer.hasInstance ? GorillaLocomotion.GTPlayer.Instance.locomotionEnabledLayers.value : 1;
            holder = new GameObject("MonkeRip blood");
            Object.DontDestroyOnLoad(holder);
            Texture2D dot = Dot();
            drops = Emitter("drops", ParticleMaterial(dot, false), true, Settings.BloodGravity, Settings.BloodBudget, null);
            mist = Emitter("mist", ParticleMaterial(dot, true), false, 0.35f, Settings.BloodBudget, null);
            Material lumps = LumpMaterial();
            chunks = Emitter("chunks", lumps, true, 1f, 200, Lump());
            chips = Emitter("chips", lumps, true, 1f, 100, Lump());
            var r = drops.GetComponent<ParticleSystemRenderer>();
            r.renderMode = ParticleSystemRenderMode.Stretch;   // longer along its speed (GILLA: about 3x)
            r.lengthScale = 1.2f;
            r.velocityScale = 0.006f;
            // A drop that lands becomes a splat: a stretched drop lying still had no direction and drew as a triangle.
            var col = drops.collision;
            col.lifetimeLoss = 1f;
            col.sendCollisionMessages = true;
            drops.gameObject.AddComponent<DropHits>();
            return true;
        }

        static ParticleSystem Emitter(string name, Material mat, bool collide, float gravity, int max, Mesh mesh)
        {
            var go = new GameObject(name);
            go.transform.SetParent(holder.transform, false);
            go.SetActive(false);   // set up before it starts
            var ps = go.AddComponent<ParticleSystem>();
            var main = ps.main;
            main.loop = true;
            main.playOnAwake = false;
            main.simulationSpace = ParticleSystemSimulationSpace.World;
            main.maxParticles = max;
            main.gravityModifier = gravity;
            main.startSpeed = 0f;
            var emission = ps.emission; emission.enabled = false;
            var shape = ps.shape; shape.enabled = false;
            var size = ps.sizeOverLifetime;
            size.enabled = true;
            size.size = new ParticleSystem.MinMaxCurve(1f, new AnimationCurve(new Keyframe(0f, 1f), new Keyframe(0.85f, 1f), new Keyframe(1f, 0f)));   // shrinks away at the end
            if (collide)
            {
                var col = ps.collision;
                col.enabled = true;
                col.type = ParticleSystemCollisionType.World;
                col.mode = ParticleSystemCollisionMode.Collision3D;
                col.collidesWith = walk | (1 << Layers.Debris);   // the world, and dummies and pieces (blood stains them)
                col.dampen = 0.85f;   // heavy damping, almost no bounce (GILLA)
                col.bounce = 0.05f;
                col.radiusScale = 0.5f;
                col.quality = ParticleSystemCollisionQuality.High;   // Medium let every drop fall through the floor
            }
            var r = go.GetComponent<ParticleSystemRenderer>();
            r.sharedMaterial = mat;
            r.shadowCastingMode = ShadowCastingMode.Off;
            r.receiveShadows = false;
            if (mesh != null) { r.renderMode = ParticleSystemRenderMode.Mesh; r.mesh = mesh; }
            go.SetActive(true);
            ps.Play();
            return ps;
        }

        static Material ParticleMaterial(Texture2D dot, bool soft)
        {
            if (!soft && Looks.Drop != null)
            {
                var ours = new Material(Looks.Drop) { name = "MonkeRip drop" };
                LogManager.Info("blood drop shader: " + ours.shader.name);
                return ours;
            }
            Shader sh = Shader.Find("Universal Render Pipeline/Particles/Unlit") ?? Shader.Find("Universal Render Pipeline/Unlit") ?? Pieces.FleshMaterial.shader;
            var m = new Material(sh) { name = soft ? "MonkeRip mist" : "MonkeRip drop" };
            m.SetTexture("_BaseMap", dot);
            m.SetColor("_BaseColor", Color.white);
            if (soft)
            {
                m.SetFloat("_Surface", 1f);
                m.SetFloat("_Blend", 0f);
                m.SetInt("_SrcBlend", (int)BlendMode.SrcAlpha);
                m.SetInt("_DstBlend", (int)BlendMode.OneMinusSrcAlpha);
                m.SetInt("_ZWrite", 0);
                m.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
                m.renderQueue = (int)RenderQueue.Transparent;
            }
            else
            {
                m.SetFloat("_AlphaClip", 1f);   // blood is opaque: a crisp round drop
                m.SetFloat("_Cutoff", 0.5f);
                m.EnableKeyword("_ALPHATEST_ON");
                m.renderQueue = (int)RenderQueue.AlphaTest;
            }
            LogManager.Info("blood " + m.name + " shader: " + sh.name);
            return m;
        }

        // Lit, coloured per particle (flesh red or bone white), a little wet. URP Lit ignores particle colours.
        static Material LumpMaterial()
        {
            Shader sh = Shader.Find("Universal Render Pipeline/Particles/Lit") ?? Shader.Find("Universal Render Pipeline/Particles/Unlit") ?? Pieces.FleshMaterial.shader;
            var m = new Material(sh) { name = "MonkeRip lump" };
            m.SetColor("_BaseColor", Color.white);
            m.SetFloat("_Smoothness", 0.45f);
            LogManager.Info("blood lump shader: " + sh.name);
            return m;
        }

        // A round dot with a soft rim.
        static Texture2D Dot()
        {
            const int n = 32;
            var t = new Texture2D(n, n, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp, name = "MonkeRip drop" };
            var px = new Color32[n * n];
            for (int y = 0; y < n; y++)
                for (int x = 0; x < n; x++)
                {
                    float d = new Vector2(x - n / 2f + 0.5f, y - n / 2f + 0.5f).magnitude / (n / 2f);
                    px[y * n + x] = new Color32(255, 255, 255, (byte)(255 * Mathf.Clamp01((1f - d) * 4f)));
                }
            t.SetPixels32(px);
            t.Apply();
            return t;
        }

        // A small lumpy ball for flesh chunks and chips.
        static Mesh Lump()
        {
            var src = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            Mesh m = Object.Instantiate(src.GetComponent<MeshFilter>().sharedMesh);
            Object.Destroy(src);
            Vector3[] v = m.vertices;
            // By position, so the copies of a vertex along the sphere's seams move together and no crack opens.
            for (int i = 0; i < v.Length; i++) v[i] *= 0.75f + 0.5f * Mathf.Repeat(Mathf.Sin(Vector3.Dot(v[i], new Vector3(12.9898f, 78.233f, 37.719f))) * 43758.5453f, 1f);
            m.vertices = v;
            m.RecalculateNormals();
            m.RecalculateBounds();
            return m;
        }

        // Hold Y: every bleeding source stops (drops already flying land and fade).
        public static void Stop() => sources.Clear();

        public static void Clear()
        {
            sources.Clear();
            if (holder != null) Object.Destroy(holder);
            holder = null;
        }
    }
}

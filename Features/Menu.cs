using System;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.Rendering;

namespace MonkeRip
{
    public enum Tool { None, Dummy }

    // The menu: tap left Y (not together with X: X+Y opens the Valyx Camera tablet) for a board over your left
    // hand; press it with your right index fingertip. MonoSandbox's layout as a reference (tabs down one side, square tiles),
    // drawn flat: a dark board, brightness to rank things, the accent only on a tool that is on.
    public static class Menu
    {
        const float W = 0.30f, H = 0.22f;   // m
        const float Left = -0.138f, Top = 0.098f, HeadY = 0.088f, BodyTop = 0.068f;   // inside 1.2 cm of padding
        const float TabX = -0.105f, TabW = 0.066f, TabH = 0.024f, TabGap = 0.006f;
        const float GridLeft = -0.062f, Tile = 0.0455f, TileGap = 0.006f, TilePad = 0.006f;   // 4 tiles a row
        const float CmPerFontSize = 0.115f;                  // a TextMeshPro line at a 0.01 object scale is about fontSize x this tall
        enum Section { Gun, Entity, Explosion }

        // Solid colours from the mockup, not white at low alpha: the game blends in linear space, where a 9 % white
        // overlay comes out mid grey instead of a faint lift.
        static readonly Color Board = Hex(0x131417), Accent = new Color(0.13f, 0.83f, 0.93f), Ink = Hex(0x0F1012),
            TileOff = Hex(0x1F2227), TileLit = Hex(0x2B2F35), TileText = Hex(0xE2E5E9),
            TabOn = Hex(0x28292C), TabLit = Hex(0x1C1D20), TabText = Hex(0x8B929C), TabTextLit = Hex(0xA9B0BA),
            Line = Hex(0x47484B), LineLit = Hex(0x6A6B6F), Soft = Hex(0xD5D9DF), Dim = Hex(0x8A9099), Faint = Hex(0x858B94);

        sealed class Item
        {
            public string Id; public Vector2 Center, Half; public Transform Group;
            public Material Fill, Rim; public TextMeshPro Label, State;
            public Func<bool> Selected; public Action OnPress; public GameObject Page;   // shown with this page (null: always)
            public bool Tab; public float Hover, Lit, PressAt = -1f, Ready;
        }

        static GameObject root, gunPage, entityPage, explosionPage;
        static Transform pivot;
        static TextMeshPro hint;
        static AudioSource audio;
        static AudioClip click, tabClick, openSound, closeSound;
        static readonly List<Item> items = new List<Item>();
        static readonly List<KeyValuePair<Material, Color>> fills = new List<KeyValuePair<Material, Color>>();
        static readonly List<KeyValuePair<TextMeshPro, Color>> labels = new List<KeyValuePair<TextMeshPro, Color>>();
        static readonly List<UnityEngine.Object> made = new List<UnityEngine.Object>();
        static readonly Poke poke = new Poke();
        static Section section = Section.Entity;
        static bool open, yWas, chord;
        static float shown;
        static Shader shader;
        static TMP_FontAsset font;

        public static Tool Tool { get; private set; }
        public static bool IsOpen => open;

        // Made at start-up so the first open does not stall.
        public static void Warm() { if (root == null) Build(); }

        public static void Tick()
        {
            ControllerInputPoller input = ControllerInputPoller.instance;
            VRRig rig = ArmUtilities.LocalRig;
            if (input == null || rig == null) return;
            bool y = input.leftControllerSecondaryButton, x = input.leftControllerPrimaryButton;
            if (y && !yWas) chord = x;
            if (y && x) chord = true;
            if (!y && yWas && !chord) SetOpen(!open, rig);
            yWas = y;

            if (root == null || !root.activeSelf) return;
            float dt = Time.deltaTime, now = Time.time;
            shown = Mathf.MoveTowards(shown, open ? 1f : 0f, dt / (open ? 0.25f : 0.18f));
            if (!open && shown <= 0f) { root.SetActive(false); return; }
            float a = shown * shown * (3f - 2f * shown);
            pivot.localScale = Vector3.one * (0.94f + 0.06f * a);

            Vector3 tip = pivot.InverseTransformPoint(ArmUtilities.IndexTip(rig, false));
            if (open && shown >= 1f && poke.Step(tip, dt, W * 0.5f, H * 0.5f)) Hit(poke.Point);
            foreach (var f in fills) SetColor(f.Key, new Color(f.Value.r, f.Value.g, f.Value.b, f.Value.a * a));
            foreach (var l in labels) if (l.Key != null) l.Key.color = new Color(l.Value.r, l.Value.g, l.Value.b, l.Value.a * a);
            foreach (var it in items) Animate(it, tip, now, dt, a);
            string want = section == Section.Entity ? (Tool == Tool.Dummy ? "Right grip aims, trigger places a dummy." : "Tap Dummy to pick it.")
                : section == Section.Gun ? "Guns go here, each one a tile." : "";
            if (hint != null && hint.text != want) hint.text = want;
        }

        // For the test tool: press a button by its name, as a finger would.
        public static void Press(string id)
        {
            Warm();
            foreach (var it in items) if (it.Id == id) { Activate(it, Time.time); return; }
            LogManager.Info("menu: no button " + id);
        }

        static void SetOpen(bool on, VRRig rig)
        {
            Warm();
            Transform hand = rig.leftHand != null ? rig.leftHand.rigTarget : null;
            if (hand == null) return;
            if (root.transform.parent != hand)
            {
                root.transform.SetParent(hand, false);
                root.transform.localPosition = new Vector3(Settings.MenuOffset[0], Settings.MenuOffset[1], Settings.MenuOffset[2]);
                root.transform.localEulerAngles = new Vector3(Settings.MenuTurn[0], Settings.MenuTurn[1], Settings.MenuTurn[2]);
            }
            open = on;
            if (on) root.SetActive(true);
            poke.Reset();
            audio.PlayOneShot(on ? openSound : closeSound);
            LogManager.Info("menu " + (on ? "open" : "closed"));
        }

        static void Hit(Vector2 p)
        {
            float now = Time.time;
            foreach (var it in items)
            {
                if (it.Page != null && !it.Page.activeSelf) continue;
                // About 4 mm of forgiveness round each button (Valyx Camera).
                if (Mathf.Abs(p.x - it.Center.x) > it.Half.x + 0.004f || Mathf.Abs(p.y - it.Center.y) > it.Half.y + 0.004f) continue;
                if (now >= it.Ready) Activate(it, now);
                return;
            }
        }

        static void Activate(Item it, float now)
        {
            it.Ready = now + (it.Tab ? 0.4f : 0.25f);
            it.PressAt = now;
            GorillaTagger.Instance.StartVibration(false, 0.25f, 0.035f);
            audio.PlayOneShot(it.Tab ? tabClick : click);
            LogManager.Info("menu: " + it.Id);
            it.OnPress();
        }

        static void Animate(Item it, Vector3 tip, float now, float dt, float a)
        {
            bool near = Mathf.Abs(tip.x - it.Center.x) < it.Half.x + 0.003f && Mathf.Abs(tip.y - it.Center.y) < it.Half.y + 0.003f && tip.z > -0.04f && tip.z < 0.01f;
            it.Hover = Mathf.MoveTowards(it.Hover, near ? 1f : 0f, dt / 0.12f);
            it.Lit = Mathf.MoveTowards(it.Lit, it.Selected() ? 1f : 0f, dt / 0.15f);
            float press = 0f;
            if (it.PressAt >= 0f)
            {
                press = 1f - Mathf.Clamp01((now - it.PressAt) / 0.2f);
                if (press <= 0f) it.PressAt = -1f;
            }
            float glow = Mathf.Max(it.Hover, press);
            Color text, box;
            if (it.Tab)
            {
                // The picked tab is white on a slightly lighter fill; the others are dim words that brighten as the fingertip nears.
                text = Color.Lerp(Color.Lerp(TabText, TabTextLit, glow), Color.white, it.Lit);
                box = Color.Lerp(Color.Lerp(new Color(Board.r, Board.g, Board.b, 0f), TabLit, glow), TabOn, it.Lit);
            }
            else
            {
                // A tile brightens as the fingertip nears and when pressed, and fills with the accent while its tool is on.
                text = Color.Lerp(Color.Lerp(it.Rim != null ? Soft : TileText, Color.white, glow), Ink, it.Lit);
                box = Color.Lerp(Color.Lerp(TileOff, TileLit, glow), Accent, it.Lit);
            }
            if (it.Label != null) it.Label.color = new Color(text.r, text.g, text.b, text.a * a);
            SetColor(it.Fill, new Color(box.r, box.g, box.b, box.a * a));
            Color line = Color.Lerp(Line, LineLit, glow);
            SetColor(it.Rim, new Color(line.r, line.g, line.b, a));
            if (it.State != null)
            {
                string s = it.Lit > 0.5f ? "On" : "Off";
                if (it.State.text != s) it.State.text = s;
                it.State.color = new Color(text.r, text.g, text.b, 0.8f * a);
            }
            it.Group.localScale = Vector3.one * (1f + 0.02f * it.Hover - 0.03f * press);
        }

        static void SetSection(Section s)
        {
            section = s;
            gunPage.SetActive(s == Section.Gun);
            entityPage.SetActive(s == Section.Entity);
            explosionPage.SetActive(s == Section.Explosion);
        }

        static void SetTool(Tool t)
        {
            Tool = t;
            LogManager.Info("dummy tool " + (t == Tool.Dummy ? "on" : "off"));
        }

        // ---------------------------------------------------------------- the board

        static void Build()
        {
            root = new GameObject("MonkeRip menu");
            made.Add(root);
            root.SetActive(false);
            pivot = new GameObject("MonkeRip menu pivot").transform;
            pivot.SetParent(root.transform, false);
            audio = root.AddComponent<AudioSource>();
            audio.playOnAwake = false;
            audio.spatialBlend = 1f;
            audio.volume = 0.5f;
            audio.rolloffMode = AudioRolloffMode.Linear;
            audio.minDistance = 0.3f;
            audio.maxDistance = 4f;
            MakeSounds();

            // The board hides what is behind it (it writes depth), a faint light rim round it; everything else draws on top.
            Fading(Shape(pivot, Rounded(W, H, 0.010f), new Vector3(0f, 0f, 0.002f), 2990, true), Board);
            Fading(Shape(pivot, Rounded(W + 0.003f, H + 0.003f, 0.0115f), new Vector3(0f, 0f, 0.003f), 2989, false), new Color(1f, 1f, 1f, 0.12f));

            var name = Label(pivot, "MonkeRip", new Vector2(Left, HeadY), 0.015f, 0.14f, Color.white, TextAlignmentOptions.Left);
            if (name != null) name.fontStyle = FontStyles.Bold;
            var clear = new Item { Id = "Clear", Center = new Vector2(-Left - 0.027f, HeadY), Half = new Vector2(0.027f, 0.010f), Selected = () => false, OnPress = Dummies.Clear };
            clear.Group = Group(pivot, clear);
            clear.Rim = Shape(clear.Group, Ring(0.054f, 0.020f, 0.010f, 0.0012f), new Vector3(0f, 0f, 0.0005f), 2995, false).sharedMaterial;
            clear.Label = Text(clear.Group, "Clear all", Vector2.zero, 0.0085f, 0.046f, Color.white, TextAlignmentOptions.Center);
            items.Add(clear);

            Section[] order = { Section.Entity, Section.Gun, Section.Explosion };
            for (int i = 0; i < order.Length; i++)
            {
                Section s = order[i];
                var tab = new Item { Id = s.ToString(), Center = new Vector2(TabX, BodyTop - TabH * 0.5f - i * (TabH + TabGap)), Half = new Vector2(TabW * 0.5f, TabH * 0.5f),
                    Tab = true, Selected = () => section == s, OnPress = () => SetSection(s) };
                tab.Group = Group(pivot, tab);
                tab.Fill = Shape(tab.Group, Rounded(TabW, TabH, 0.006f), new Vector3(0f, 0f, 0.0005f), 2995, false).sharedMaterial;
                tab.Label = Text(tab.Group, s.ToString(), new Vector2(-TabW * 0.5f + 0.008f, 0f), 0.011f, TabW - 0.016f, Color.white, TextAlignmentOptions.Left);
                if (tab.Label != null) tab.Label.fontStyle = FontStyles.Bold;
                items.Add(tab);
            }

            gunPage = Page();
            entityPage = Page();
            explosionPage = Page();
            TileButton(new Item { Id = "Dummy", Center = Slot(0), Half = Vector2.one * (Tile * 0.5f), Page = entityPage,
                Selected = () => Tool == Tool.Dummy, OnPress = () => SetTool(Tool == Tool.Dummy ? Tool.None : Tool.Dummy) }, entityPage.transform, "Dummy");
            Soon(gunPage.transform, Slot(0), "Pistol");
            Label(explosionPage.transform, "Coming soon", new Vector2(GridLeft, BodyTop - 0.008f), 0.0115f, 0.2f, Color.white, TextAlignmentOptions.Left);
            Label(explosionPage.transform, "Explosives come after guns.", new Vector2(GridLeft, BodyTop - 0.021f), 0.008f, 0.2f, Dim, TextAlignmentOptions.Left);
            hint = Label(pivot, "", new Vector2(Left, -Top + 0.004f), 0.0075f, -Left * 2f, Dim, TextAlignmentOptions.Left);
            SetSection(section);
        }

        static Vector2 Slot(int i) =>
            new Vector2(GridLeft + Tile * 0.5f + (i % 4) * (Tile + TileGap), BodyTop - Tile * 0.5f - (i / 4) * (Tile + TileGap));

        static GameObject Page()
        {
            var page = new GameObject("MonkeRip menu page");
            page.transform.SetParent(pivot, false);
            return page;
        }

        // A square tile: its name low on the left with On or Off under it; Animate colours it.
        static void TileButton(Item it, Transform parent, string label)
        {
            it.Group = Group(parent, it);
            it.Fill = Shape(it.Group, Rounded(Tile, Tile, 0.007f), new Vector3(0f, 0f, 0.0005f), 2995, false).sharedMaterial;
            it.Label = Text(it.Group, label, new Vector2(-Tile * 0.5f + TilePad, -0.005f), 0.0085f, Tile - TilePad * 2f, Color.white, TextAlignmentOptions.Left);
            if (it.Label != null) it.Label.fontStyle = FontStyles.Bold;
            it.State = Text(it.Group, "Off", new Vector2(-Tile * 0.5f + TilePad, -0.0135f), 0.0065f, Tile - TilePad * 2f, Color.white, TextAlignmentOptions.Left);
            items.Add(it);
        }

        // A tool still to come: a faint outline with dim words, nothing to press.
        static void Soon(Transform page, Vector2 at, string label)
        {
            var g = new GameObject("MonkeRip menu soon").transform;
            g.SetParent(page, false);
            g.localPosition = at;
            Fading(Shape(g, Ring(Tile, Tile, 0.007f, 0.0012f), new Vector3(0f, 0f, 0.0005f), 2995, false), Line);
            var name = Label(g, label, new Vector2(-Tile * 0.5f + TilePad, -0.005f), 0.0085f, Tile - TilePad * 2f, Faint, TextAlignmentOptions.Left);
            if (name != null) name.fontStyle = FontStyles.Bold;
            Label(g, "Soon", new Vector2(-Tile * 0.5f + TilePad, -0.0135f), 0.0065f, Tile - TilePad * 2f, Faint, TextAlignmentOptions.Left);
        }

        static Color Hex(int rgb) => new Color((rgb >> 16 & 255) / 255f, (rgb >> 8 & 255) / 255f, (rgb & 255) / 255f);

        static Transform Group(Transform parent, Item it)
        {
            var g = new GameObject("MonkeRip menu " + it.Id).transform;
            g.SetParent(parent, false);
            g.localPosition = new Vector3(it.Center.x, it.Center.y, 0f);
            return g;
        }

        // ---------------------------------------------------------------- building blocks

        static void MakeSounds()
        {
            click = Tone("click", 0.05f, t => (Mathf.Sin(6.283f * 2300f * t) * 0.5f + Mathf.Sin(6.283f * 3400f * t) * 0.2f) * Mathf.Exp(-t / 0.007f));
            tabClick = Tone("tab", 0.08f, t => (Mathf.Sin(6.283f * 1150f * t) * 0.6f + Mathf.Sin(6.283f * 1730f * t) * 0.2f) * Mathf.Exp(-t / 0.012f));
            openSound = Tone("open", 0.18f, t => Mathf.Sin(6.283f * (260f + 1400f * t) * t) * Mathf.Sin(Mathf.PI * t / 0.18f) * 0.3f);
            closeSound = Tone("close", 0.14f, t => Mathf.Sin(6.283f * (620f - 1500f * t) * t) * Mathf.Sin(Mathf.PI * t / 0.14f) * 0.25f);
        }

        static AudioClip Tone(string name, float seconds, Func<float, float> f)
        {
            const int Rate = 44100;
            int n = (int)(Rate * seconds);
            var data = new float[n];
            for (int i = 0; i < n; i++) data[i] = f(i / (float)Rate);
            int pos = 0;   // filled by a reader like Sounds' clips (SetData's span overload does not resolve in this build)
            AudioClip clip = AudioClip.Create("MonkeRip menu " + name, n, 1, Rate, false, buffer =>
            {
                for (int i = 0; i < buffer.Length; i++) buffer[i] = pos + i < data.Length ? data[pos + i] : 0f;
                pos += buffer.Length;
            }, p => pos = p);
            made.Add(clip);
            return clip;
        }

        static void SetColor(Material m, Color c)
        {
            if (m == null) return;
            if (m.HasProperty("_BaseColor")) m.SetColor("_BaseColor", c);   // URP ignores material.color
            if (m.HasProperty("_Color")) m.SetColor("_Color", c);
        }

        static void Fading(MeshRenderer r, Color c) => fills.Add(new KeyValuePair<Material, Color>(r.sharedMaterial, c));

        // A flat see-through shape facing -Z; the queue orders the layers, so text (3000) always draws over them.
        static MeshRenderer Shape(Transform parent, Mesh mesh, Vector3 at, int queue, bool writesDepth)
        {
            if (shader == null)
                foreach (string n in new[] { "Universal Render Pipeline/Unlit", "Sprites/Default", "Unlit/Color" })
                    if ((shader = Shader.Find(n)) != null) break;
            var m = new Material(shader) { name = "MonkeRip menu" };
            if (m.HasProperty("_Surface")) m.SetFloat("_Surface", 1f);
            if (m.HasProperty("_SrcBlend")) m.SetFloat("_SrcBlend", (float)BlendMode.SrcAlpha);
            if (m.HasProperty("_DstBlend")) m.SetFloat("_DstBlend", (float)BlendMode.OneMinusSrcAlpha);
            if (m.HasProperty("_ZWrite")) m.SetFloat("_ZWrite", writesDepth ? 1f : 0f);
            if (m.HasProperty("_Cull")) m.SetFloat("_Cull", 0f);   // both sides: the back shows when the hand turns
            m.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
            m.SetOverrideTag("RenderType", "Transparent");
            m.renderQueue = queue;
            SetColor(m, Color.clear);
            made.Add(m);
            var go = new GameObject("MonkeRip menu shape");
            go.transform.SetParent(parent, false);
            go.transform.localPosition = at;
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            var r = go.AddComponent<MeshRenderer>();
            r.sharedMaterial = m;
            r.shadowCastingMode = ShadowCastingMode.Off;
            r.receiveShadows = false;
            return r;
        }

        // The edge of a rounded rectangle, counter-clockwise from its right side.
        static List<Vector3> Loop(float w, float h, float r)
        {
            const int Seg = 6;
            r = Mathf.Clamp(r, 0f, Mathf.Min(w, h) * 0.5f);
            float hx = w * 0.5f - r, hy = h * 0.5f - r;
            var v = new List<Vector3>();
            for (int c = 0; c < 4; c++)
                for (int s = 0; s <= Seg; s++)
                {
                    float ang = (c + s / (float)Seg) * Mathf.PI * 0.5f;
                    v.Add(new Vector3((c == 0 || c == 3 ? hx : -hx) + Mathf.Cos(ang) * r, (c < 2 ? hy : -hy) + Mathf.Sin(ang) * r, 0f));
                }
            return v;
        }

        static Mesh Rounded(float w, float h, float r)
        {
            var v = Loop(w, h, r);
            int n = v.Count;
            v.Insert(0, Vector3.zero);
            var tris = new int[n * 3];
            for (int i = 0; i < n; i++) { tris[i * 3] = 0; tris[i * 3 + 1] = (i + 1) % n + 1; tris[i * 3 + 2] = i + 1; }
            return MakeMesh(v, tris);
        }

        // An outline t thick inside the rounded rectangle's edge.
        static Mesh Ring(float w, float h, float r, float t)
        {
            var v = Loop(w, h, r);
            int n = v.Count;
            v.AddRange(Loop(w - 2f * t, h - 2f * t, r - t));
            var tris = new int[n * 6];
            for (int i = 0; i < n; i++)
            {
                int j = (i + 1) % n;
                tris[i * 6] = i; tris[i * 6 + 1] = j; tris[i * 6 + 2] = n + i;
                tris[i * 6 + 3] = j; tris[i * 6 + 4] = n + j; tris[i * 6 + 5] = n + i;
            }
            return MakeMesh(v, tris);
        }

        static Mesh MakeMesh(List<Vector3> v, int[] tris)
        {
            var m = new Mesh { name = "MonkeRip menu shape" };
            m.SetVertices(v);
            m.triangles = tris;
            m.RecalculateBounds();
            made.Add(m);
            return m;
        }

        // Text that fades with the board at its own colour. A left-aligned text starts at `at`; a centred one is centred on it.
        static TextMeshPro Label(Transform parent, string text, Vector2 at, float lineHeight, float width, Color color, TextAlignmentOptions align)
        {
            var t = Text(parent, text, at, lineHeight, width, color, align);
            if (t != null) labels.Add(new KeyValuePair<TextMeshPro, Color>(t, color));
            return t;
        }

        static TextMeshPro Text(Transform parent, string text, Vector2 at, float lineHeight, float width, Color color, TextAlignmentOptions align)
        {
            if (font == null)
            {
                try { TMP_FontAsset d = TMP_Settings.defaultFontAsset; if (d != null && d.HasCharacter('A')) font = d; }
                catch (Exception) { }   // TMP_Settings can be missing
                if (font == null)
                    foreach (TMP_FontAsset f in Resources.FindObjectsOfTypeAll<TMP_FontAsset>())
                        if (f != null && f.HasCharacter('A')) { font = f; break; }
                if (font == null) { LogManager.Warn("menu: no TextMeshPro font, labels left out"); return null; }
            }
            var go = new GameObject("MonkeRip menu text");
            go.transform.SetParent(parent, false);
            float cx = align == TextAlignmentOptions.Center ? at.x : at.x + width * 0.5f;
            go.transform.localPosition = new Vector3(cx, at.y, 0f);
            go.transform.localScale = Vector3.one * 0.01f;   // the text rect is then in centimetres
            var t = go.AddComponent<TextMeshPro>();
            t.font = font;
            t.fontSize = lineHeight * 100f / CmPerFontSize;
            t.alignment = align;
            t.color = new Color(color.r, color.g, color.b, 0f);
            t.textWrappingMode = TextWrappingModes.NoWrap;
            t.overflowMode = TextOverflowModes.Ellipsis;
            t.enableAutoSizing = true;   // a long word shrinks to fit
            t.fontSizeMax = t.fontSize;
            t.fontSizeMin = t.fontSize * 0.5f;
            t.richText = false;
            t.rectTransform.sizeDelta = new Vector2(width * 100f, lineHeight * 100f * 1.6f);   // taller than a line, or it hides
            t.text = text;
            return t;
        }

        public static void Dispose()
        {
            foreach (var o in made) if (o != null) UnityEngine.Object.Destroy(o);
            made.Clear();
            items.Clear();
            fills.Clear();
            labels.Clear();
            root = gunPage = entityPage = explosionPage = null;
            pivot = null;
            hint = null;
            audio = null;
            font = null;
            open = false;
            shown = 0f;
            Tool = Tool.None;
        }
    }
}

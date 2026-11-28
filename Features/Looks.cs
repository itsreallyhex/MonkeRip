using System;
using UnityEngine;

namespace MonkeRip
{
    // Our own shaders (flesh, the stain and wound overlay, blood), built in unity/ and carried inside the DLL. Without them
    // everything falls back to the game's stock shaders.
    public static class Looks
    {
        static AssetBundle bundle;
        static bool tried;
        static Material flesh, skin, splat, drop;

        public static bool Ready => Load();
        public static Material Flesh => Load() ? flesh : null;
        public static Material Splat => Load() ? splat : null;
        public static Material Drop => Load() ? drop : null;
        public static Material NewSkin() => Load() ? new Material(skin) : null;

        static bool Load()
        {
            if (tried) return flesh != null;
            tried = true;
            try
            {
                using (var st = typeof(Looks).Assembly.GetManifestResourceStream("MonkeRip.monkerip.bundle"))
                {
                    if (st == null) { LogManager.Warn("looks bundle missing: stock shaders"); return false; }
                    var bytes = new byte[st.Length];
                    int read = 0;
                    while (read < bytes.Length) { int n = st.Read(bytes, read, bytes.Length - read); if (n <= 0) break; read += n; }
                    bundle = AssetBundle.LoadFromMemory(bytes);
                }
                if (bundle == null) { LogManager.Warn("looks bundle did not load: stock shaders"); return false; }
                flesh = Get("mr_flesh"); skin = Get("mr_skin"); splat = Get("mr_splat"); drop = Get("mr_drop");
                if (flesh == null || skin == null || splat == null || drop == null) { flesh = null; LogManager.Warn("looks bundle incomplete: stock shaders"); return false; }
                flesh.SetColor("_Meat", new Color(Settings.FleshMeat[0], Settings.FleshMeat[1], Settings.FleshMeat[2]));
                flesh.SetColor("_Clot", new Color(Settings.FleshClot[0], Settings.FleshClot[1], Settings.FleshClot[2]));
                flesh.SetFloat("_Wet", Settings.FleshWet);
                flesh.SetFloat("_Scale", Settings.FleshNoise);
                LogManager.Info("looks: " + flesh.shader.name + ", " + skin.shader.name + ", " + splat.shader.name);
                return true;
            }
            catch (Exception e) { LogManager.Warn("looks: " + e.Message); flesh = null; return false; }
        }

        static Material Get(string name)
        {
            Material m = bundle.LoadAsset<Material>(name);
            if (m == null || !m.shader.isSupported) { LogManager.Warn("looks: " + name + (m == null ? " missing" : " not supported here")); return null; }
            return m;
        }

        // A rig's fur colour, for the rim of its torn ends: a dummy's own tint, else the body's material.
        public static Color FurOf(Renderer body)
        {
            if (body == null) return new Color(0.5f, 0.32f, 0.18f);
            if (body.HasPropertyBlock())
            {
                var block = new MaterialPropertyBlock();
                body.GetPropertyBlock(block, 0);
                if (!block.isEmpty && block.HasColor("_BaseColor")) return block.GetColor("_BaseColor");
            }
            Material m = body.sharedMaterial;
            if (m == null) return new Color(0.5f, 0.32f, 0.18f);
            return m.HasProperty("_BaseColor") ? m.GetColor("_BaseColor") : m.color;
        }

        public static void Unload()
        {
            if (bundle != null) bundle.Unload(true);
            bundle = null;
            flesh = skin = splat = drop = null;
            tried = false;
        }
    }
}

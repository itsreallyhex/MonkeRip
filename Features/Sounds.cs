using System.Collections.Generic;
using System.IO;
using UnityEngine;

namespace MonkeRip
{
    // Every MonkeRip sound, from one pool of 3D voices (GILLA's player): recorded CC0 clips embedded as WAV (list in SOUNDS.md)
    // and a few code-made thuds. A kind's variants are picked at random, never the same one twice running.
    public static class Sounds
    {
        public enum Kind { Grab, Tear, Snap, Splatter, Punch, Thud, Gush, Splat, Drip }

        const int Voices = 24;
        const float SameWindow = 0.08f, SameDistance = 2f;   // a kind plays at most twice this close in time and space

        sealed class Recent { public Kind Kind; public Vector3 At; public float Time; }

        static readonly Dictionary<Kind, List<AudioClip>> clips = new Dictionary<Kind, List<AudioClip>>();
        static readonly Dictionary<Kind, int> lastVariant = new Dictionary<Kind, int>();
        static readonly List<Recent> recent = new List<Recent>();
        static AudioSource[] voices;
        static GameObject holder;
        static int nextVoice;

        // layer: one of several sounds made together on purpose (a body split's tear layers), so the repeat limit lets it through.
        public static void Play(Kind kind, Vector3 at, float volume, float pitchLow, float pitchHigh, bool layer = false)
        {
            if (!Ready()) return;
            List<AudioClip> set;
            if (!clips.TryGetValue(kind, out set) || set.Count == 0) return;
            float now = Time.time;
            recent.RemoveAll(r => now - r.Time > SameWindow);
            if (!layer)
            {
                int near = 0;
                foreach (var r in recent) if (r.Kind == kind && (r.At - at).sqrMagnitude < SameDistance * SameDistance) near++;
                if (near >= 2) return;
            }
            recent.Add(new Recent { Kind = kind, At = at, Time = now });

            int last, v = Random.Range(0, set.Count);
            if (set.Count > 1 && lastVariant.TryGetValue(kind, out last) && v == last) v = (v + 1 + Random.Range(0, set.Count - 1)) % set.Count;
            lastVariant[kind] = v;

            AudioSource s = voices[nextVoice];   // the oldest voice gives way
            nextVoice = (nextVoice + 1) % Voices;
            s.Stop();
            s.transform.position = at;
            s.clip = set[v];
            s.volume = Mathf.Clamp01(volume * Mathf.Pow(10f, Random.Range(-1.5f, 1.5f) / 20f));
            s.pitch = Random.Range(pitchLow, pitchHigh);
            s.Play();
        }

        static bool Ready()
        {
            if (voices != null && holder != null) return true;
            holder = new GameObject("MonkeRip sounds");
            Object.DontDestroyOnLoad(holder);
            voices = new AudioSource[Voices];
            for (int i = 0; i < Voices; i++)
            {
                var go = new GameObject("voice");
                go.transform.SetParent(holder.transform, false);
                var s = go.AddComponent<AudioSource>();
                s.playOnAwake = false;
                s.spatialBlend = 1f;
                s.rolloffMode = AudioRolloffMode.Linear;
                s.minDistance = 1f;
                s.maxDistance = 25f;
                s.dopplerLevel = 0f;
                voices[i] = s;
            }
            if (clips.Count == 0) Load();
            return true;
        }

        // Embedded "Sounds/<kind>-<n>.wav" files, plus the code-made thuds.
        static void Load()
        {
            var asm = typeof(Sounds).Assembly;
            foreach (string name in asm.GetManifestResourceNames())
            {
                if (!name.StartsWith("MonkeRip.Sounds.") || !name.EndsWith(".wav")) continue;
                string file = name.Substring("MonkeRip.Sounds.".Length);
                int dash = file.IndexOf('-');
                Kind kind;
                if (dash <= 0 || !System.Enum.TryParse(file.Substring(0, dash), true, out kind)) continue;
                using (Stream st = asm.GetManifestResourceStream(name))
                using (var ms = new MemoryStream())
                {
                    st.CopyTo(ms);
                    int rate;
                    float[] samples = Wav.Read(ms.ToArray(), out rate);
                    if (samples != null) Add(kind, Clip(file, samples, rate));
                }
            }
            for (int seed = 3; seed <= 5; seed++) Add(Kind.Punch, Clip("punch" + seed, Synth.Punch(seed), Synth.Rate));
            for (int seed = 6; seed <= 8; seed++) Add(Kind.Thud, Clip("thud" + seed, Synth.Thud(seed), Synth.Rate));
            int total = 0;
            foreach (var kv in clips) total += kv.Value.Count;
            LogManager.Info("sounds: " + total + " clips in " + clips.Count + " kinds");
        }

        static void Add(Kind kind, AudioClip clip)
        {
            List<AudioClip> set;
            if (!clips.TryGetValue(kind, out set)) clips[kind] = set = new List<AudioClip>();
            set.Add(clip);
        }

        static AudioClip Clip(string name, float[] data, int rate)
        {
            int pos = 0;
            // Built from a reader: SetData(float[]) does not compile against the game's .NET 4.8 references.
            return AudioClip.Create("MonkeRip " + name, data.Length, 1, rate, false, buffer =>
            {
                for (int i = 0; i < buffer.Length; i++) buffer[i] = pos + i < data.Length ? data[pos + i] : 0f;
                pos += buffer.Length;
            }, p => pos = p);
        }

        public static void Clear()
        {
            if (holder != null) Object.Destroy(holder);
            holder = null;
            voices = null;
            foreach (var kv in clips) foreach (var c in kv.Value) if (c != null) Object.Destroy(c);
            clips.Clear();
        }
    }

}

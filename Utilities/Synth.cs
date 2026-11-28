using System;

namespace MonkeRip
{
    // Sounds made from maths, so nothing is licensed or shipped as a file. No Unity calls: checked and written to WAV outside the game.
    public static class Synth
    {
        public const int Rate = 44100;

        // A dull grab: a low thump with a little skin slap on top.
        public static float[] Grab(int seed)
        {
            var rng = new Random(seed);
            int n = (int)(Rate * 0.09);
            var s = new float[n];
            float lp = 0f;
            for (int i = 0; i < n; i++)
            {
                float t = i / (float)Rate;
                float thump = (float)Math.Sin(2 * Math.PI * (95 - 30 * t / 0.09) * t) * (float)Math.Exp(-t * 45);
                lp += 0.25f * ((float)(rng.NextDouble() * 2 - 1) - lp);
                float slap = lp * (float)Math.Exp(-t * 120);
                s[i] = 0.7f * thump + 0.5f * slap;
            }
            return Normalize(s, 0.8f);
        }

        // A wet tear: crackling bursts that thin out, a squelch sweeping down, and a pop where it lets go.
        public static float[] Tear(int seed)
        {
            var rng = new Random(seed);
            int n = (int)(Rate * 0.6);
            var s = new float[n];
            float lp = 0f, lp2 = 0f, burst = 0f;
            double phase = 0;
            for (int i = 0; i < n; i++)
            {
                float t = i / (float)Rate;
                float density = 0.004f * (float)Math.Exp(-t * 5);        // chance of a new crackle each sample
                if (rng.NextDouble() < density) burst = 0.6f + (float)rng.NextDouble() * 0.4f;
                burst *= 0.9985f;
                float noise = (float)(rng.NextDouble() * 2 - 1);
                lp += 0.35f * (noise - lp);                                // tearing fibres
                lp2 += 0.04f * (noise - lp2);                              // wet body
                float crackle = lp * burst;
                double f = 210 * Math.Exp(-t * 3) + 60;                    // squelch sweeping down
                phase += 2 * Math.PI * f / Rate;
                float squelch = (float)Math.Sin(phase + 3 * lp2) * (float)Math.Exp(-t * 6) * 0.6f;
                float pop = t < 0.03f ? (float)Math.Sin(2 * Math.PI * 70 * t) * (1 - t / 0.03f) : 0f;
                s[i] = crackle + squelch + lp2 * 1.5f * (float)Math.Exp(-t * 4) + pop * 0.8f;
            }
            return Normalize(s, 0.9f);
        }

        // A punch: a deep body thud with a wet smack on top.
        public static float[] Punch(int seed)
        {
            var rng = new Random(seed);
            int n = (int)(Rate * 0.18);
            var s = new float[n];
            float lp = 0f, lp2 = 0f;
            for (int i = 0; i < n; i++)
            {
                float t = i / (float)Rate;
                float thud = (float)Math.Sin(2 * Math.PI * (70 - 25 * t / 0.18) * t) * (float)Math.Exp(-t * 22);
                float noise = (float)(rng.NextDouble() * 2 - 1);
                lp += 0.5f * (noise - lp);
                lp2 += 0.08f * (noise - lp2);
                float smack = lp * (float)Math.Exp(-t * 90) + lp2 * 2f * (float)Math.Exp(-t * 30);
                s[i] = 0.9f * thud + 0.6f * smack;
            }
            return Normalize(s, 0.9f);
        }

        // Something heavy and soft landing: a low thump, a dull slap, no ring.
        public static float[] Thud(int seed)
        {
            var rng = new Random(seed);
            int n = (int)(Rate * 0.16);
            var s = new float[n];
            float lp = 0f;
            for (int i = 0; i < n; i++)
            {
                float t = i / (float)Rate;
                float thump = (float)Math.Sin(2 * Math.PI * (58 - 20 * t / 0.16) * t) * (float)Math.Exp(-t * 30);
                lp += 0.06f * ((float)(rng.NextDouble() * 2 - 1) - lp);
                s[i] = thump + lp * 2.5f * (float)Math.Exp(-t * 40);
            }
            return Normalize(s, 0.9f);
        }

        static float[] Normalize(float[] s, float peak)
        {
            float max = 1e-6f;
            foreach (float v in s) max = Math.Max(max, Math.Abs(v));
            for (int i = 0; i < s.Length; i++) s[i] = s[i] / max * peak;
            int fade = Math.Min(s.Length, Rate / 200);                     // 5 ms fade-out, no click at the end
            for (int i = 0; i < fade; i++) s[s.Length - 1 - i] *= i / (float)fade;
            return s;
        }

        public static byte[] Wav(float[] s)
        {
            var b = new byte[44 + s.Length * 2];
            void Str(int at, string v) { for (int i = 0; i < 4; i++) b[at + i] = (byte)v[i]; }
            void I32(int at, int v) { b[at] = (byte)v; b[at + 1] = (byte)(v >> 8); b[at + 2] = (byte)(v >> 16); b[at + 3] = (byte)(v >> 24); }
            void I16(int at, int v) { b[at] = (byte)v; b[at + 1] = (byte)(v >> 8); }
            Str(0, "RIFF"); I32(4, 36 + s.Length * 2); Str(8, "WAVE"); Str(12, "fmt "); I32(16, 16); I16(20, 1); I16(22, 1);
            I32(24, Rate); I32(28, Rate * 2); I16(32, 2); I16(34, 16); Str(36, "data"); I32(40, s.Length * 2);
            for (int i = 0; i < s.Length; i++) I16(44 + i * 2, (short)Math.Round(Math.Max(-1f, Math.Min(1f, s[i])) * 32767));
            return b;
        }
    }
}

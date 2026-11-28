namespace MonkeRip
{
    // A 16-bit PCM WAV, mixed to mono. No Unity calls: checked outside the game.
    public static class Wav
    {
        public static float[] Read(byte[] b, out int rate)
        {
            rate = 0;
            if (b == null || b.Length < 44 || b[0] != 'R' || b[1] != 'I' || b[2] != 'F' || b[3] != 'F') return null;
            int channels = 0, bits = 0, at = 12;
            while (at + 8 <= b.Length)
            {
                string id = "" + (char)b[at] + (char)b[at + 1] + (char)b[at + 2] + (char)b[at + 3];
                int size = b[at + 4] | (b[at + 5] << 8) | (b[at + 6] << 16) | (b[at + 7] << 24);
                int body = at + 8;
                if (size < 0 || body + size > b.Length) size = b.Length - body;
                if (id == "fmt " && size >= 16)
                {
                    channels = b[body + 2] | (b[body + 3] << 8);
                    rate = b[body + 4] | (b[body + 5] << 8) | (b[body + 6] << 16) | (b[body + 7] << 24);
                    bits = b[body + 14] | (b[body + 15] << 8);
                }
                else if (id == "data")
                {
                    if (bits != 16 || channels < 1) return null;
                    int frames = size / (2 * channels);
                    var s = new float[frames];
                    for (int f = 0; f < frames; f++)
                    {
                        float sum = 0f;
                        for (int c = 0; c < channels; c++)
                        {
                            int i = body + (f * channels + c) * 2;
                            sum += (short)(b[i] | (b[i + 1] << 8)) / 32768f;
                        }
                        s[f] = sum / channels;
                    }
                    return s;
                }
                at = body + size + (size & 1);
            }
            return null;
        }
    }
}

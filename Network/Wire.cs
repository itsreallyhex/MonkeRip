namespace MonkeRip
{
    // Left and Right are whole arms (torn at the shoulder); the forearms come off at the elbow, hand included; the head at the neck.
    public enum Part : byte { Left = 0, Right = 1, Body = 2, LeftForearm = 3, RightForearm = 4, Head = 5 }

    // "MRIP", version, kind, payload. No game or Unity calls, so it is checked outside the game.
    public static class Wire
    {
        public const byte Version = 4;
        public const byte KindState = 1, KindRip = 2, KindHello = 3;   // a hello asks for a state back
        const byte M0 = (byte)'M', M1 = (byte)'R', M2 = (byte)'I', M3 = (byte)'P';

        public static byte[] State(byte flags) => new byte[] { M0, M1, M2, M3, Version, KindState, flags };
        public static byte[] Hello(byte flags) => new byte[] { M0, M1, M2, M3, Version, KindHello, flags };

        public static byte[] Rip(int target, Part part) => new byte[]
        {
            M0, M1, M2, M3, Version, KindRip,
            (byte)target, (byte)(target >> 8), (byte)(target >> 16), (byte)(target >> 24),
            (byte)part
        };

        public static bool TryRead(object data, out byte kind, out byte flags, out int target, out Part part)
        {
            kind = flags = 0; target = 0; part = Part.Left;
            var b = data as byte[];
            if (b == null || b.Length < 7 || b[0] != M0 || b[1] != M1 || b[2] != M2 || b[3] != M3 || b[4] != Version) return false;
            kind = b[5];
            if (kind == KindState || kind == KindHello) { flags = b[6]; return flags <= BodyState.All; }
            if (kind != KindRip || b.Length < 11 || b[10] >= BodyState.PartCount) return false;
            target = b[6] | (b[7] << 8) | (b[8] << 16) | (b[9] << 24);
            part = (Part)b[10];
            return true;
        }
    }
}

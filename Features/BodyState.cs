namespace MonkeRip
{
    // What is missing from one player's body and when it comes back. No game or Unity calls.
    public sealed class BodyState
    {
        // One flag per part: 1 << (int)part.
        public const byte LeftGone = 1, RightGone = 2, Halved = 4, LeftForearm = 8, RightForearm = 16, Headless = 32, All = 63;
        public const byte PartCount = 6;
        public const float RegrowSeconds = 15f, RespawnSeconds = 5f;

        readonly float[] back = new float[PartCount];

        public byte Flags { get; private set; }

        public bool Has(byte flag) => (Flags & flag) != 0;

        public bool CanLose(Part part) => CanLose(Flags, part);

        public static byte FlagOf(Part p) => (byte)(1 << (int)p);
        public static Part Arm(bool left) => left ? Part.Left : Part.Right;
        public static Part Forearm(bool left) => left ? Part.LeftForearm : Part.RightForearm;
        public static bool IsForearm(Part p) => p == Part.LeftForearm || p == Part.RightForearm;
        public static bool IsLeft(Part p) => p == Part.Left || p == Part.LeftForearm;
        public static bool IsArm(Part p) => p != Part.Body && p != Part.Head;

        // Torn in half or headless: down until respawn.
        public static bool Dead(byte f) => (f & (Halved | Headless)) != 0;

        // The whole arm is off, or the body is torn in half.
        public static bool ArmGone(byte f, bool left) => (f & (Halved | FlagOf(Arm(left)))) != 0;

        // The hand is off: the forearm went, or the whole arm.
        public static bool HandGone(byte f, bool left) => ArmGone(f, left) || (f & FlagOf(Forearm(left))) != 0;

        // Still there to hold or hit, even on a body that is down (a headless body can still be carried).
        public static bool On(byte flags, Part part)
        {
            if (part == Part.Body) return (flags & Halved) == 0;
            if (part == Part.Head) return !Dead(flags);
            bool left = IsLeft(part);
            return IsForearm(part) ? !HandGone(flags, left) : !ArmGone(flags, left);
        }

        // Only halving ends tearing: a headless body still loses its arms or gets torn in half.
        public static bool CanLose(byte flags, Part part) => (flags & Halved) == 0 && On(flags, part);

        // Null when applied, otherwise why not.
        public string Lose(Part part, float now)
        {
            if (!CanLose(part)) return Has(Halved) ? "already torn in half" : part == Part.Head ? "already headless" : "already gone";
            Flags |= FlagOf(part);
            back[(int)part] = now + (IsArm(part) ? RegrowSeconds : RespawnSeconds);
            if (part == Part.Left || part == Part.Right) Flags &= (byte)~FlagOf(Forearm(part == Part.Left));   // the whole arm went, forearm and all
            return null;
        }

        // True when something came back.
        public bool Tick(float now)
        {
            byte before = Flags;
            if (Dead(Flags))
            {
                Part killed = Has(Halved) ? Part.Body : Part.Head;
                if (now >= back[(int)killed]) Flags = 0;
            }
            else
                for (int p = 0; p < PartCount; p++)
                    if (IsArm((Part)p) && (Flags & (1 << p)) != 0 && now >= back[p]) Flags &= (byte)~(1 << p);
            return Flags != before;
        }

        public void Reset() => Flags = 0;
    }
}

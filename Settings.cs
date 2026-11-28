namespace MonkeRip
{
    // Every value tuned by feel, in one place for the settings menu later. Distances are for a normal-size monkey (x avatar scale).
    public static class Settings
    {
        // Grabbing
        public const float GrabReach = 0.10f;        // hand to a part's surface
        public const float GrabGrace = 0.25f;        // a grab can still catch this long after the grip was pressed
        public const float MissLogRange = 0.8f;      // a missed grip this close to someone is logged
        public const float PalmOffset = 0.07f;       // from the wrist toward the fingers
        public const float UpperArmRadius = 0.06f, ForearmRadius = 0.05f, HandLength = 0.08f;
        public const float GlideRate = 28f;          // per second: the held spot slides into your hand instead of popping (GILLA)
        public const float IndexCurl = 0.9f, ThumbCurl = 0.7f;   // your own fingers stay at least this closed while holding (GILLA)

        // Holding: a held thing hangs from your hand on a stiff joint at the spot you grabbed and turns freely
        public const float HoldRate = 30f;           // rad/s: how stiffly it follows the hand (spring = mass x rate²)
        public const float HoldMaxAccel = 80f;       // m/s²: the most the hand can pull it, so walls and weight still win
        public const float HoldDamping = 1.5f;       // of critical: above 1 so a held body settles instead of wobbling
        public const float DropDistance = 1.5f;      // a held thing left this far behind (snagged, through a wall) is let go
        // ...and turns toward your wrist's turn on a soft spring (fully free, a held limb spun in place)
        public const float HoldTurnRate = 8f;        // rad/s: how loosely it follows the wrist (low: sags and swings more)
        public const float HoldTurnDamping = 1f;     // of critical
        public const float HoldTurnArm = 0.2f;       // m: the least lever its weight is reckoned to hang on, so a centre grab still follows

        // Strain: one hand holds the torso, the other pulls; strain is how far the hands spread since the second grip (GILLA)
        public const float TearSpread = 0.2f;        // tears the moment the hands are this much further apart
        public const float StrainRise = 18f;         // per second, how fast the drawn strain follows the spread
        public const float StrainFall = 4f;          // per second, how fast it falls back after a hand lets go

        // Tearing
        public const float CutLow = 0.3f, CutHigh = 0.7f;     // a body tears within this part of its height
        public const float BodyMass = 60f;                    // kg; parts are Dempster/Winter fractions of it
        public const float ArmMass = 0.05f, ForearmMass = 0.022f, HalfMass = 0.5f, HeadMass = 0.081f;
        public const float ArmCenterOfMass = 0.44f;           // down the arm from the shoulder
        public const float MaxPieceSpeed = 2f;                // a freed part keeps the body's motion, no more
        // Torn parts (GILLA's numbers as a start)
        public const float FlatSeconds = 1.5f, FlatRate = 6f, MaxFlatSpin = 5f;   // a dropped torso half is turned to lie down (GILLA)
        public const float UpperShare = 0.5f, ForeShare = 0.35f, HandShare = 0.15f;   // a torn arm's mass per link (GILLA 1 / 0.7 / 0.3 kg)
        public const float ElbowMax = 140f;          // degrees an elbow bends, one way only
        public const float WristSwing = 40f, WristTwist = 30f;
        public const float MaxThrow = 9f, MaxSpin = 25f;   // a let-go piece keeps its own speed, capped (m/s, rad/s)
        public const float WallGap = 0.05f;          // a piece let go of behind a wall is put this far in front of it
        public const float SettleDistance = 0.02f, SettleAngle = 3f, SettleSeconds = 1.5f;   // that still for that long: frozen
        public const float HeadBox = 0.85f;          // a torn head's box, of its size (GILLA)
        public const int SolverIterations = 20, SolverVelocityIterations = 8;   // jointed bodies, so chains do not shake (GILLA)
        // On the floor (dummies slid and rolled): friction wins over the map's, roll about a capsule's own axis
        // dies out at this rate per second, and below these speeds the rest settles at SettleDrag per second
        public const float GroundFriction = 0.9f, RollDrag = 6f, SettleSpeed = 0.4f, SettleSpin = 1.5f, SettleDrag = 3f;
        public const float HeldFriction = 0.1f;      // while held: slides along walls and floors instead of snagging as you spin

        // The dummy: physical all over. Masses kept within 10:1 of each other: a 60 kg torso on 2 kg arms
        // shook in the hand
        public const float DummyTorsoMass = 20f, DummyUpperArmMass = 2.5f, DummyForearmMass = 2f, DummyHeadMass = 4f;
        public const float DummyArmDamping = 5f;     // angular damping of its arm segments, so they hang instead of swinging on
        public const float NeckTwist = 25f, NeckSwing = 40f;   // its head's loose joint (GILLA)
        // Posing: let go gently, its joints hold the angle you left them at; thrown, hit or landing this fast
        // it goes limp, and holds whatever pose it lies still in for PoseStillSeconds
        public const float PoseRate = 35f;           // rad/s: how stiffly a joint holds its pose (at 25 a lifted hand sagged 15 cm)
        public const float PoseDamping = 1f;         // of critical
        public const float PoseMaxAngle = 30f;       // degrees: past this far off its pose a joint pushes no harder, so a blow gets through
        public const float PoseLooseSpeed = 3f;      // m/s: a throw, a hit or a landing (a 0.46 m drop) this fast and it goes limp
        public const float PoseStillSpeed = 0.15f, PoseStillSpin = 0.6f, PoseStillSeconds = 0.5f;
        // A dummy hitting the world this fast into the surface (a slam, a throw, a fall) loses the part that hit, at
        // the whole body's speed (Blows.Landing). At 6/10 m/s a short drop tore off 3-4 parts.
        public const float ImpactTear = 9f;          // m/s: an arm or the head comes off (a 4 m fall)
        public const float ImpactSplit = 14f;        // m/s: the body splits (a 10 m fall)
        public const float ImpactGrace = 2f;         // s after spawning: its own tipping over never counts
        public const float ImpactGap = 0.5f;         // s: one part per landing

        // The menu (tap left Y), in the left drawn hand's own space. The turn is the Valyx Camera tablet's, tuned in a headset:
        // facing the eyes, tilted 40 degrees back. The board's middle sits 22 cm up its own face from the hand, which
        // keeps its lower edge where the smaller card's was once fingers stopped poking through it, and 3 cm to the
        // left, clear of the Valyx tablet beside the hand.
        public static readonly float[] MenuOffset = { 0.03f, 0.141f, 0.169f };    // m
        public static readonly float[] MenuTurn = { -130f, 0f, 180f };             // degrees
        // The dummy tool: point with right grip held, the trigger places.
        public const float PlaceRange = 15f;         // m from your fingertip
        public const float PlaceSlope = 0.6f;        // the surface must face up at least this much (about 53 degrees of slope)

        // Look, at full strain (GILLA)
        public const float ShoulderOut = 0.08f;      // of the arm's length: the joint it tears at is drawn pulled out
        public const float ArmStretch = 0.15f;       // the arm bones drawn this much longer
        public const float BodyStretch = 0.15f;      // the torso drawn this much longer between your hands
        public const float NeckOut = 0.06f;          // m: a pulled head drawn this far off its neck

        // Hits (GILLA). Speeds in m/s and distances in m x avatar size
        // Raised from GILLA's 1.5 / 2 / 0.12 m: half of all knocks were 2-3 m/s reaches, real punches 4-12 m/s
        public const float PunchSpeed = 3f;          // a fist on someone you hold, relative to the holding hand
        public const float FreePunchSpeed = 4f;      // a fist with nothing held, relative to your body (walking does not count)
        public const float PunchPeakSeconds = 0.2f;  // a hand slows as it lands, so its top speed counts this long
        public const float PunchReach = 0.05f;       // fist to the body's surface: a touch, not near
        public const float PunchGap = 0.35f;         // seconds between two punches of one hand
        public const float FreeHandSeconds = 0.4f;   // a hand must have held nothing this long to free-punch
        public const float PushMin = 2.5f, PushMax = 4.5f, PushCap = 5f, PushUp = 0.5f;   // a free punch knocks a dummy this fast
        public const float SlamSpeed = 2.5f, SlamMaxSpeed = 30f, SlamAfter = 0.2f;   // a held thing hitting a wall or floor this fast
        public const float WoundTorso = 0.035f, WoundHead = 0.032f, WoundArm = 0.024f;   // m (GILLA)
        public const float WoundGrow = 1.25f, WoundMaxGrow = 1.8f, WoundNear = 0.7f;   // a hit within 0.7 of a wound's radius grows it
        public const float WoundDepth = 0.7f;        // how deep the hole goes, of its radius
        public const float WetSeconds = 60f;         // fresh blood dries matte over this long; its colour never fades
        public const float SplashReach = 2.4f;       // m x √strength: bodies this near a tear get spattered (GILLA)
        public const int SplashDrops = 14;           // spatters on a body right at the tear, fewer further off
        public const float PunchImpulse = 0.6f;      // kg: the fist's weight a punch hands the body it lands on

        // Blood (GILLA's numbers as a start; tune with the profiler and by eye)
        public const int SprayDrops = 160;           // drops in a torn limb's first gush (strength 1)
        public const float SprayCone = 62f, SpraySlow = 1.4f, SprayFast = 7f;   // degrees wide, m/s
        public const float BloodGravity = 1.2f;
        // Torn flesh (our Flesh shader, set at load): plain dark red with soft clots. Brighter red with near-black clots 2 cm apart
        // read as watermelon.
        public static readonly float[] FleshMeat = { 0.30f, 0.03f, 0.025f }, FleshClot = { 0.16f, 0.012f, 0.01f };   // RGB
        public const float FleshWet = 0.6f;          // gloss (0.85 sparkled white)
        public const float FleshNoise = 110f;        // clots per metre
        public const float StumpSeconds = 4f, PieceSeconds = 2f, BeatFade = 0.78f;   // heartbeat sprays, each 0.78 of the last
        public const int StumpBeats = 6, PieceBeats = 3;
        public const float StumpDrips = 20f;         // s of dripping after the heartbeats
        public const float BurstStrength = 0.5f;     // a punch's spray, of a torn limb's
        public const int BurstChunks = 11, BurstChips = 5;
        public const int BloodBudget = 3000, SprayMax = 600;   // drops alive at once, refilling over BudgetRefill s
        public const float BudgetRefill = 1.2f;
        // Splats on the world (GILLA): half-size of a drop's mark in m, how long a grazing one streaks, how many a frame
        public const float SplatMin = 0.012f, SplatMax = 0.035f, SplatStreak = 3f;   // GILLA's 4.5 read as feathers from a lying body
        public const int SplatsPerFrame = 40;
        public const float SplatLife = 55f, SplatFade = 10f;   // s: then gone over the last SplatFade
        public const float StumpStain = 0.07f, DropStain = 0.35f;   // m round a stump soaked; how much one drop landing on fur adds (0-1)
        public const float WoundStain = 0.03f, PalmStain = 0.035f;  // m: blood round a punch, on the palm that holds a torn piece
        public const float PoolStump = 0.14f, PoolHalf = 0.22f, PoolSeconds = 4f;   // pools spreading under a stump or a half

        // Landing thuds (GILLA): m/s into the surface; a run of bounces ends after LandRun seconds without one
        public const float LandQuiet = 0.7f, LandFull = 4f, LandMin = 0.25f, LandGap = 0.15f, LandRun = 1.5f;
        public const int LandMax = 3;

        // Haptics: amplitude 0-1, seconds
        public const float GrabTick = 0.25f, ReleaseTick = 0.12f, TickLength = 0.04f;
        public const float PullTick = 0.4f, PullTickLength = 0.08f;       // the second hand takes hold of a limb (GILLA)
        public const float MiddleTick = 0.8f, MiddleTickLength = 0.15f;   // ... of the torso
        public const float StrainBuzz = 0.5f, StrainBuzzFrom = 0.05f;     // strain² x this every frame, nothing under this strain
        public const float TearPulse = 1f, TearPulseLength = 0.3f;
        public const float PunchPulse = 1f, PunchPulseLength = 0.2f, PunchHoldPulse = 0.5f, PunchHoldLength = 0.1f;   // GILLA
        public const float SlamPulse = 1f, SlamPulseLength = 0.3f;
    }
}

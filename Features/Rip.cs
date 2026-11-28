using System;
using System.Collections.Generic;
using GorillaLocomotion;
using UnityEngine;

namespace MonkeRip
{
    // The ripper only asks; the victim's own game checks that the ripper's hand was really on the part, applies it and
    // tells everyone. So a modified copy cannot rip people from across the map.
    public sealed class Rip : IDisposable
    {
        public static Rip Instance;

        const float ReachRadius = 0.30f;   // the victim's check is looser: the ripper's hand arrives late over the network
        const float RipWindow = 1.5f;      // and the ripper has pulled away by the time the request arrives
        const float Cooldown = 0.4f;
        const float PieceWait = 2f;        // a hand that tore something waits this long for the piece to appear

        sealed class Peer { public byte Flags; }

        sealed class Grab
        {
            public int Actor; public Part Part; public string Shape;
            public Transform Bone; public Vector3 Local;   // the touched spot, in the space of the bone it moves with
            public bool Palm; public float Time;
            public Vector3 Hand, Real;                      // this frame: the drawn hand, and the real controller
        }

        // Two hands on one player: one holds the torso, the other pulls a part (or the torso too).
        sealed class Pair
        {
            public Grab A, B; public bool Outer;            // the two grips, and which holds further out, decided once
            public int Actor, Puller; public Part Part;
            public float DrawnStart, RealStart, Time;
            public Vector3 Axis;                            // holding hand to pulling hand
            public readonly Tension Tension = new Tension();
        }

        // A hand that just tore a part keeps gripping, and takes the piece that comes off when it appears.
        // Piece: the one it takes, held from the next Update, where grabs read the hand too.
        sealed class Keep { public int Actor; public Part Part; public bool Palm; public Vector3 At; public float Time; public Rigidbody Piece; public Vector3 PieceAt; }

        public readonly BodyState Me = new BodyState();
        readonly RipNet net;
        readonly Dictionary<int, Peer> peers = new Dictionary<int, Peer>();
        readonly Dictionary<long, float> handNear = new Dictionary<long, float>();
        readonly Dictionary<int, byte> seen = new Dictionary<int, byte>();
        readonly Grab[] grabs = new Grab[2];
        readonly Keep[] keeps = new Keep[2];
        readonly bool[] holdingPiece = new bool[2], wasGripping = new bool[2], missLogged = new bool[2];
        readonly float[] pressedAt = { -10f, -10f }, smearAt = new float[2];
        readonly List<int> candidates = new List<int>();
        Pair pair, fading;   // fading: a pull let go of without a tear, its drawn stretch easing back

        // Both hands on one loose torso half, one on its torso and the other on an arm or the head still on it (GILLA).
        sealed class PiecePull { public Rigidbody Part; public int Puller; public float DrawnStart, RealStart, Time; public readonly Tension Tension = new Tension(); }
        PiecePull piecePull;
        float lastAccepted = -10f;
        Ragdoll doll;
        readonly Hits hits = new Hits();
        readonly bool[] gripNow = new bool[2], holdNow = new bool[2];
        readonly int?[] heldActor = new int?[2];
        readonly Vector3[] realNow = new Vector3[2];

        public Rip(RipNet network)
        {
            Instance = this;
            net = network;
            net.StateReceived += OnState;
            net.RipReceived += OnRip;
            net.RoomChanged += OnRoomChanged;
            Application.onBeforeRender += DrawStretch;
        }

        // Actor numbers start over in each room.
        void OnRoomChanged()
        {
            peers.Clear();
            seen.Clear();
            handNear.Clear();
            Stains.ClearAll();   // leaving a room cleans everyone
        }

        // The hand is gone, with its forearm or the whole arm.
        public bool LeftGone => BodyState.HandGone(Me.Flags, true);
        public bool RightGone => BodyState.HandGone(Me.Flags, false);

        public bool Holding(bool left) => grabs[left ? 0 : 1] != null || holdingPiece[left ? 0 : 1];

        public void Tick()
        {
            float now = Time.time;
            if (Me.Tick(now))
            {
                if (doll != null && !BodyState.Dead(Me.Flags)) { doll.End(); doll = null; }
                LogManager.Info("grew back, now " + Describe(Me.Flags));
                Changed();
            }
            net.Tick(Me.Flags);
            Candidates(now);
            TrackHandsNearMe(now);
            DetectGrabs(now);
            PullApart(now);
            PullPiece(now);
            for (int h = 0; h < 2; h++)
            {
                gripNow[h] = wasGripping[h];
                holdNow[h] = grabs[h] != null || holdingPiece[h];
                heldActor[h] = grabs[h] != null ? grabs[h].Actor : (int?)null;
                realNow[h] = RealHand(h == 0);
            }
            hits.Tick(ArmUtilities.LocalRig, now, Time.deltaTime, gripNow, holdNow, heldActor, realNow);
            if (doll != null) doll.Tick();
        }

        public void LateTick()
        {
            VRRig mine = ArmUtilities.LocalRig;
            if (mine != null) Apply(mine, ArmUtilities.LocalActor, Me.Flags);
            foreach (VRRig rig in VRRigCache.ActiveRigs)
            {
                if (rig == null || rig.isOfflineVRRig || rig.Creator == null) continue;
                int actor = rig.Creator.ActorNumber;
                Peer p;
                Apply(rig, actor, peers.TryGetValue(actor, out p) ? p.Flags : (byte)0);
            }
            foreach (var kv in ArmUtilities.StandIns) Apply(kv.Value, kv.Key, FlagsOf(kv.Key));
        }

        // The one way a part comes off: "this part, at this spot, pushed this way". Tearing calls it; a bullet or a blast would too.
        // For the body, the cut lies across `push`. pulled: torn off by hands (a wetter snap is heard).
        public void Remove(int actor, Part part, Vector3 at, Vector3 push, bool pulled = false)
        {
            Feel.Torn(at, part, pulled);
            if (part == Part.Body) Pieces.CutAt(ArmUtilities.RigOf(actor), at, push);
            if (Dummies.Is(actor)) Dummies.Lose(actor, part);   // only on this screen, so nothing to ask
            else net.SendRip(actor, part);
        }

        void Apply(VRRig rig, int actor, byte flags)
        {
            // Pieces only for a change seen happen, not for the state a late joiner first hears.
            byte before;
            bool known = seen.TryGetValue(actor, out before);
            byte lost = known ? (byte)(flags & ~before) : (byte)0, back = known ? (byte)(before & ~flags) : (byte)0;
            seen[actor] = flags;
            // The pull's drawn stretch goes first: pieces and torn ends were made with the joint drawn pulled out (ShoulderOut,
            // NeckOut), so torn ends floated off the body in the pull's direction and torn arms kept the stretch.
            if (lost != 0) BoneNudge.ReleaseAll();
            for (int p = 0; p < BodyState.PartCount; p++)
            {
                if ((lost & (1 << p)) == 0) continue;
                var watch = System.Diagnostics.Stopwatch.StartNew();
                GameObject[] made = Pieces.Spawn(rig, (Part)p);
                double pieces = watch.Elapsed.TotalMilliseconds;
                TakePiece(actor, (Part)p, made);
                Blood.Torn(rig, (Part)p, made);
                LogManager.Info("tearing " + (Part)p + " off took " + watch.Elapsed.TotalMilliseconds.ToString("F1") + " ms on this frame (pieces " + pieces.ToString("F1") + ")");
            }
            // A part that grows back comes back clean; a respawn cleans the whole body.
            if (BodyState.Dead(back)) { Wounds.Clear(actor, null); Stains.Clean(rig); }
            else for (int p = 0; p < BodyState.PartCount; p++) if ((back & (1 << p)) != 0) { Wounds.Clear(actor, (Part)p); Stains.CleanPart(rig, (Part)p); }

            bool halved = (flags & BodyState.Halved) != 0, headless = (flags & BodyState.Headless) != 0;
            ArmUtilities.SetHeadShown(rig, !headless);
            foreach (bool left in new[] { true, false })
                ArmUtilities.SetArmShown(rig, left, !BodyState.ArmGone(flags, left), !BodyState.HandGone(flags, left));
            Pieces.SetBodyHidden(rig, halved);
        }

        // Other players known to run the mod, and your dummies. Never you: your hands are next to your own arms all the time.
        void Candidates(float now)
        {
            candidates.Clear();
            foreach (var kv in peers) if (ArmUtilities.RigOf(kv.Key) != null) candidates.Add(kv.Key);   // still in the room
            candidates.AddRange(Dummies.Actors);
        }

        byte FlagsOf(int actor)
        {
            if (actor == ArmUtilities.LocalActor) return Me.Flags;
            if (Dummies.Is(actor)) return Dummies.FlagsOf(actor);
            Peer p;
            return peers.TryGetValue(actor, out p) ? p.Flags : (byte)0;
        }

        static long Key(int actor, Part part) => ((long)actor << 3) | (long)part;

        // Victim side: remember when each player's usable hand was on each of my parts.
        void TrackHandsNearMe(float now)
        {
            VRRig mine = ArmUtilities.LocalRig;
            if (mine == null) return;
            float reach = ReachRadius * ArmUtilities.Scale(mine);
            foreach (int actor in candidates)
            {
                if (Dummies.Is(actor)) continue;   // dummies never rip
                VRRig rig = ArmUtilities.RigOf(actor);
                if (rig == null) continue;
                byte flags = FlagsOf(actor);
                for (int h = 0; h < 2; h++)
                {
                    bool left = h == 0;
                    if (BodyState.HandGone(flags, left)) continue;
                    Vector3 hand = ArmUtilities.Hand(rig, left);
                    for (byte p = 0; p < BodyState.PartCount; p++)
                    {
                        Part part = (Part)p;
                        if (!Me.CanLose(part)) continue;
                        if (ArmUtilities.DistanceToPart(hand, mine, part) < reach) handNear[Key(actor, part)] = now;
                    }
                }
            }
        }

        // Ripper side: grip any part of someone to hold it; holding never tears by itself.
        void DetectGrabs(float now)
        {
            VRRig mine = ArmUtilities.LocalRig;
            var input = ControllerInputPoller.instance;
            if (mine == null || input == null) return;
            for (int h = 0; h < 2; h++)
            {
                bool left = h == 0;
                bool gripping = left ? input.leftGrab : input.rightGrab;   // the game's own press/release gap, right for every controller
                if (gripping && !wasGripping[h]) { pressedAt[h] = now; missLogged[h] = false; }
                wasGripping[h] = gripping;
                if (!gripping || BodyState.HandGone(Me.Flags, left)) { Drop(h, now, "let go"); LetGoOfPiece(h); continue; }
                Grab g = grabs[h];
                if (g == null)
                {
                    if (holdingPiece[h]) { HoldPiece(mine, left, h); continue; }
                    if (keeps[h] != null && keeps[h].Piece != null)
                    {
                        HandHold.Hold(left, keeps[h].Piece, keeps[h].PieceAt, HandPoint(mine, left, keeps[h].Palm), Pieces.MassOf(keeps[h].Piece), Pieces.BodiesOf(keeps[h].Piece));
                        holdingPiece[h] = true;
                        continue;
                    }
                    if (keeps[h] != null) { if (now - keeps[h].Time > PieceWait) keeps[h] = null; continue; }
                    // Only just after the press (a little grace for pressing early), not by sweeping a held grip into someone.
                    if (now - pressedAt[h] <= Settings.GrabGrace)
                    {
                        grabs[h] = StartGrab(mine, left, now, h);
                        if (grabs[h] == null) PickUp(mine, left, h, now);
                    }
                    continue;
                }
                if (g.Bone == null || ArmUtilities.RigOf(g.Actor) == null || !BodyState.On(FlagsOf(g.Actor), g.Part)) { Drop(h, now, "lost it"); continue; }
                g.Hand = HandPoint(mine, left, g.Palm);
                g.Real = RealHand(left);
                HandHold.Move(left, g.Hand);
            }
        }

        // One hand on the torso and the other on a part of the same player: spreading the hands tears that part at once.
        void PullApart(float now)
        {
            float dt = Time.deltaTime;
            Grab a = grabs[0], b = grabs[1];
            Part part = Part.Body; int puller = 1;
            // Which hand holds further out is decided when the pair forms: decided every frame it flipped, so it never tore.
            bool same = pair != null && pair.A == a && pair.B == b;
            bool outer = same ? pair.Outer : a != null && b != null && Outer(a, b);
            if (a == null || b == null || a.Actor != b.Actor || !Tension.Pulls(a.Part, b.Part, outer, out part, out puller) || !BodyState.CanLose(FlagsOf(a.Actor), part))
            {
                if (pair != null)
                {
                    LogManager.Info("stopped pulling " + pair.Part + " of actor " + pair.Actor + " after " + (now - pair.Time).ToString("F2") + " s: strain peak "
                        + pair.Tension.Peak.ToString("F2") + ", spread peak " + pair.Tension.SpreadPeak.ToString("F2") + " m");
                    fading = pair;
                    pair = null;
                }
                if (fading != null) fading.Tension.Fall(dt);
                return;
            }
            if (!same || pair.Part != part || pair.Puller != puller)
            {
                pair = new Pair
                {
                    A = a, B = b, Outer = outer, Actor = a.Actor, Part = part, Puller = puller, Time = now,
                    DrawnStart = Vector3.Distance(a.Hand, b.Hand), RealStart = Vector3.Distance(a.Real, b.Real)
                };
                fading = null;
                Feel.PullStarted(puller == 0, part == Part.Body);
                LogManager.Info("pulling " + part + " of actor " + a.Actor + " with the " + (puller == 0 ? "left" : "right") + " hand, the other holds the "
                    + grabs[1 - puller].Shape + " (hands "
                    + pair.DrawnStart.ToString("F2") + " m apart, controllers " + pair.RealStart.ToString("F2") + " m)");
            }
            Grab pull = grabs[puller], hold = grabs[1 - puller];
            float drawn = Vector3.Distance(a.Hand, b.Hand), real = Vector3.Distance(a.Real, b.Real);
            bool torn = pair.Tension.Step(Tension.Spread(drawn, pair.DrawnStart, real, pair.RealStart, ArmUtilities.Scale(ArmUtilities.LocalRig)), dt);
            pair.Axis = pull.Hand - hold.Hand;
            Feel.Strain(true, pair.Tension.Value);
            Feel.Strain(false, pair.Tension.Value);
            if (!torn) return;

            LogManager.Info("tore " + part + " of actor " + pair.Actor + " (pulled by the " + pull.Shape + ") after " + (now - pair.Time).ToString("F2") + " s: hands "
                + (drawn - pair.DrawnStart).ToString("F2") + " m further apart, controllers " + (real - pair.RealStart).ToString("F2") + " m");
            // A body tears between the hands, across the line joining them; an arm where the pulling hand holds it.
            Vector3 at = Latch(pull), axis = pair.Axis;
            if (part == Part.Body) { Vector3 p = Latch(a), q = Latch(b); at = (p + q) * 0.5f; axis = q - p; }
            Feel.TearPulse(true);
            Feel.TearPulse(false);
            TearOff(pair.Actor, part, at, axis, true);
        }

        // A half held by its torso in one hand and by an arm or its head in the other: spreading the hands tears that off, like on a
        // body. The hand on it keeps holding it.
        void PullPiece(float now)
        {
            Rigidbody a = holdingPiece[0] ? HandHold.Body(true) : null, b = holdingPiece[1] ? HandHold.Body(false) : null;
            int puller = Pieces.LimbPull(a, b);
            if (puller < 0)
            {
                if (piecePull != null) LogManager.Info("stopped pulling a half's limb after " + (now - piecePull.Time).ToString("F2") + " s: spread peak " + piecePull.Tension.SpreadPeak.ToString("F2") + " m");
                piecePull = null;
                return;
            }
            VRRig mine = ArmUtilities.LocalRig;
            if (mine == null) return;
            Vector3 ha = HandPoint(mine, true, keeps[0] != null && keeps[0].Palm), hb = HandPoint(mine, false, keeps[1] != null && keeps[1].Palm);
            float drawn = Vector3.Distance(ha, hb), real = Vector3.Distance(RealHand(true), RealHand(false));
            Rigidbody part = puller == 0 ? a : b;
            if (piecePull == null || piecePull.Part != part)
            {
                piecePull = new PiecePull { Part = part, Puller = puller, DrawnStart = drawn, RealStart = real, Time = now };
                Feel.PullStarted(puller == 0, false);
                LogManager.Info("pulling a half's " + part.name + " with the " + (puller == 0 ? "left" : "right") + " hand (hands " + drawn.ToString("F2") + " m apart)");
            }
            bool torn = piecePull.Tension.Step(Tension.Spread(drawn, piecePull.DrawnStart, real, piecePull.RealStart, ArmUtilities.Scale(mine)), Time.deltaTime);
            Feel.Strain(true, piecePull.Tension.Value);
            Feel.Strain(false, piecePull.Tension.Value);
            if (!torn) return;
            Vector3 at; Part what;
            if (Pieces.TearLimb(part, out at, out what))
            {
                Feel.TearPulse(true);
                Feel.TearPulse(false);
                Feel.Torn(at, what, true);
                LogManager.Info("tore it off after " + (now - piecePull.Time).ToString("F2") + " s: hands " + (drawn - piecePull.DrawnStart).ToString("F2") + " m further apart");
            }
            piecePull = null;
        }

        // A part comes off (a pull, or a dummy hitting the world hard). A hand whose part came off takes a piece of it (a half each
        // from a body, a link each from an arm both held); a hand on what stays on (the torso, or the upper arm when the forearm
        // tore) keeps holding it.
        public void TearOff(int actor, Part part, Vector3 at, Vector3 axis, bool pulled = false)
        {
            float now = Time.time;
            if (pair != null && pair.Actor == actor) pair = null;
            fading = null;
            for (int i = 0; i < 2; i++)
            {
                Grab held = grabs[i];
                if (held == null || held.Actor != actor || !Tension.Loses(held.Part, part)) continue;
                keeps[i] = new Keep { Actor = held.Actor, Part = part, Palm = held.Palm, At = Latch(held), Time = now };
                Drop(i, now, null);
            }
            Remove(actor, part, at, axis, pulled);
        }

        // Two hands on the same arm or head: whether hand a holds further from where it hangs (shoulder or neck).
        static bool Outer(Grab a, Grab b)
        {
            if (a.Part == Part.Body || b.Part == Part.Body || a.Bone == null || b.Bone == null) return false;
            VRRig rig = ArmUtilities.RigOf(a.Actor);
            if (rig == null) return false;
            Vector3 root = ArmUtilities.Root(rig, a.Part);
            return Vector3.Distance(a.Bone.TransformPoint(a.Local), root) > Vector3.Distance(b.Bone.TransformPoint(b.Local), root);
        }

        // Each hand still gripping what it tore takes the piece nearest to where it held.
        void TakePiece(int actor, Part part, GameObject[] pieces)
        {
            VRRig mine = ArmUtilities.LocalRig;
            var taken = new List<Rigidbody>();
            for (int h = 0; h < 2 && mine != null; h++)
            {
                Keep keep = keeps[h];
                if (keep == null || keep.Actor != actor || keep.Part != part || holdingPiece[h] || keep.Piece != null) continue;
                Rigidbody best = null;
                Vector3 bestAt = keep.At;
                float bestDistance = float.MaxValue, bestScore = float.MaxValue;
                foreach (var piece in pieces)
                {
                    var body = piece != null ? piece.GetComponent<Rigidbody>() : null;
                    if (body == null || (pieces.Length > 1 && taken.Contains(body))) continue;   // each hand its own piece
                    Vector3 at = piece.GetComponent<Collider>().ClosestPoint(keep.At);
                    float d = Vector3.Distance(at, keep.At);
                    // Torso halves' boxes overlap, so a hand is often inside both: judge them by their middle instead.
                    float score = part == Part.Body ? Vector3.Distance(piece.GetComponent<Collider>().bounds.center, keep.At) : d;
                    if (score < bestScore) { bestScore = score; bestDistance = d; best = body; bestAt = at; }
                }
                if (best == null) continue;
                taken.Add(best);
                bool left = h == 0;
                keep.Piece = best;
                keep.PieceAt = bestAt;
                Stains.Hit(mine, ArmUtilities.Palm(mine, left), Settings.PalmStain * ArmUtilities.Scale(mine), 0.7f);   // a fresh torn piece bloodies the palm
                LogManager.Info((left ? "left" : "right") + " hand holds the " + part + " piece (" + best.mass.ToString("F1") + " kg, caught " + bestDistance.ToString("F2") + " m from where it held)");
            }
        }

        // A piece in the hand follows it on the hold joint; one left far behind (snagged, or through a wall) is let go, never pulled back.
        void HoldPiece(VRRig mine, bool left, int h)
        {
            Vector3 hand = HandPoint(mine, left, keeps[h] != null && keeps[h].Palm);
            HandHold.Move(left, hand);
            Rigidbody held = HandHold.Body(left);
            if (held == null) { LetGoOfPiece(h); return; }
            if (Time.time >= smearAt[h]) { smearAt[h] = Time.time + 1.5f; Stains.Hit(mine, ArmUtilities.Palm(mine, left), Settings.PalmStain * ArmUtilities.Scale(mine), 0.12f); }
            float far = Vector3.Distance(held.worldCenterOfMass, hand);
            if (far <= Settings.DropDistance * ArmUtilities.Scale(mine)) return;
            LogManager.Info((left ? "left" : "right") + " hand's piece was left " + far.ToString("F2") + " m behind, dropped");
            LetGoOfPiece(h);
        }

        // A grip that caught nobody takes a loose piece in reach instead, by its nearest part.
        void PickUp(VRRig mine, bool left, int h, float now)
        {
            Vector3 wrist = ArmUtilities.Hand(mine, left), palm = ArmUtilities.Palm(mine, left);
            Rigidbody body; Vector3 at; bool byPalm;
            if (!Pieces.Nearest(wrist, palm, Settings.GrabReach * ArmUtilities.Scale(mine), out body, out at, out byPalm)) return;
            Pieces.Wake(body);
            HandHold.Hold(left, body, at, byPalm ? palm : wrist, Pieces.MassOf(body), Pieces.BodiesOf(body));
            holdingPiece[h] = true;
            keeps[h] = new Keep { Palm = byPalm, At = at, Time = now };
            Feel.PickedUp(left, at);
            LogManager.Info((left ? "left" : "right") + " hand picked up a piece (" + body.mass.ToString("F2") + " kg part)");
        }

        void LetGoOfPiece(int h)
        {
            keeps[h] = null;
            if (!holdingPiece[h]) return;
            bool left = h == 0;
            holdingPiece[h] = false;
            Rigidbody held = HandHold.Body(left);
            VRRig mine = ArmUtilities.LocalRig;
            float heldFor = HandHold.HeldFor(left);
            HandHold.Release(left);
            if (held != null && mine != null)
            {
                float away = Vector3.Distance(held.worldCenterOfMass, ArmUtilities.Hand(mine, left));
                Vector3 v = Pieces.Throw(held, ArmUtilities.Hand(mine, left));
                LogManager.Info((left ? "left" : "right") + " hand let go of a piece (" + held.name + ") after " + heldFor.ToString("F1") + " s, "
                    + away.ToString("F2") + " m from the hand, at " + v.magnitude.ToString("F2") + " m/s");
                Feel.PutDown(left, held.worldCenterOfMass);
            }
            else Feel.Released(left);
        }

        // The touched spot now, without the stretch this screen draws on the arm.
        Vector3 Latch(Grab g)
        {
            Vector3 p = g.Bone.TransformPoint(g.Local);
            VRRig rig = g.Part == Part.Body ? null : ArmUtilities.RigOf(g.Actor);
            return rig == null ? p : p - BoneNudge.Applied(ArmUtilities.TearBone(rig, g.Part));
        }

        static Vector3 HandPoint(VRRig rig, bool left, bool palm) => palm ? ArmUtilities.Palm(rig, left) : ArmUtilities.Hand(rig, left);

        // Where the controller really is (the drawn hand stops at walls); the same point the game starts the hand from.
        static Vector3 RealHand(bool left)
        {
            if (!GTPlayer.hasInstance) return Vector3.zero;
            GTPlayer player = GTPlayer.Instance;
            Transform c = player.GetControllerTransform(left);
            return c == null ? Vector3.zero : c.position + c.rotation * player.GetHandOffset(left) * player.scale;
        }

        // why is null when the part tore.
        void Drop(int h, float now, string why)
        {
            Grab g = grabs[h];
            if (g == null) return;
            grabs[h] = null;
            HandHold.Release(h == 0);
            if (why == null) return;
            Feel.Released(h == 0);
            LogManager.Info((h == 0 ? "left" : "right") + " hand " + why + " of " + g.Part + " (" + g.Shape + ") of actor " + g.Actor + " after " + (now - g.Time).ToString("F2") + " s");
        }

        Grab StartGrab(VRRig mine, bool left, float now, int h)
        {
            Vector3 wrist = ArmUtilities.Hand(mine, left), palm = ArmUtilities.Palm(mine, left);
            var best = new ArmUtilities.Hit { Distance = float.MaxValue, Rank = float.MaxValue };
            int bestActor = 0;
            bool bestPalm = false;
            float reach = 0f;
            foreach (int actor in candidates)
            {
                VRRig rig = ArmUtilities.RigOf(actor);
                if (rig == null) continue;
                byte flags = FlagsOf(actor);
                for (int i = 0; i < 2; i++)
                {
                    ArmUtilities.Hit hit;
                    if (!ArmUtilities.Nearest(i == 0 ? wrist : palm, rig, flags, out hit) || hit.Rank >= best.Rank) continue;
                    best = hit; bestActor = actor; bestPalm = i == 1;
                    reach = Settings.GrabReach * ArmUtilities.Scale(rig);
                }
            }
            if (best.Bone == null || best.Distance >= reach)
            {
                // The numbers to tune the reach with, from the player's own log.
                if (best.Bone != null && best.Distance < Settings.MissLogRange && !missLogged[h] && now - pressedAt[h] >= Settings.GrabGrace - Time.deltaTime)
                {
                    missLogged[h] = true;
                    LogManager.Info("grip missed: nearest " + best.Shape + " of actor " + bestActor + " at " + best.Distance.ToString("F2") + " m (catches under " + reach.ToString("F2") + ")");
                }
                return null;
            }
            Vector3 hand = bestPalm ? palm : wrist;
            var g = new Grab
            {
                Actor = bestActor, Part = best.Part, Shape = best.Shape, Bone = best.Bone, Palm = bestPalm, Time = now,
                Local = best.Bone.InverseTransformPoint(best.Point), Hand = hand, Real = RealHand(left)
            };
            LogManager.Info("grabbed " + best.Shape + " (" + best.Part + ") of actor " + bestActor + " at " + best.Distance.ToString("F2") + " m from the " + (bestPalm ? "palm" : "wrist")
                + " (" + Distances(hand, ArmUtilities.RigOf(bestActor)) + ")");
            Feel.Grabbed(left, hand);
            if (Dummies.Is(bestActor)) Dummies.Grab(bestActor, best, left, hand);
            return g;
        }

        // Every part's distance from the hand, for tuning from the player's log.
        static string Distances(Vector3 hand, VRRig rig)
        {
            var parts = new string[BodyState.PartCount];
            for (int p = 0; p < parts.Length; p++) parts[p] = (Part)p + " " + ArmUtilities.DistanceToPart(hand, rig, (Part)p).ToString("F2");
            return string.Join(", ", parts);
        }

        // The pulled part drawn stretched, more the closer it is to tearing (this screen only). Run after every LateUpdate:
        // the game's arm IK writes arm bones from a job scheduled in its own LateUpdate, which would undo moves made earlier.
        void DrawStretch()
        {
            try
            {
                Pair p = pair ?? fading;
                if (p != null && p.Tension.Value > 0f) Draw(p);
                else fading = null;
                BoneNudge.ReleaseUntouched();
            }
            catch (Exception e) { LogManager.Error("stretch: " + e.Message); fading = pair = null; }
        }

        // The joint it tears at is pulled out along the pull with the hand, and the arm's skin lengthens (GILLA's look).
        static void Draw(Pair p)
        {
            VRRig rig = ArmUtilities.RigOf(p.Actor);
            if (rig == null || p.Axis.sqrMagnitude < 1e-8f) return;
            float s = p.Tension.Value, k = Settings.ArmStretch * s;
            if (p.Part == Part.Body) { BoneNudge.Stretch(ArmUtilities.BodyLeaf(rig), p.Axis, Settings.BodyStretch * s); return; }
            if (p.Part == Part.Head) { BoneNudge.Nudge(ArmUtilities.HeadBone(rig), p.Axis.normalized * (Settings.NeckOut * ArmUtilities.Scale(rig) * s)); return; }
            bool left = BodyState.IsLeft(p.Part), elbow = BodyState.IsForearm(p.Part);
            Transform upper, fore, hand, upperSkin, foreSkin;
            ArmUtilities.ArmBones(rig, left, out upper, out fore, out hand);
            ArmUtilities.ArmLeaves(rig, left, out upperSkin, out foreSkin);
            if (upper == null || fore == null || hand == null) return;
            // shortcut: lengths are read from the bones as drawn, so the stretch settles near k/(1-k) instead of k; tune by feel.
            Vector3 upperLength = fore.position - upper.position, foreLength = hand.position - fore.position;
            Vector3 joint = p.Axis.normalized * (Settings.ShoulderOut * (upperLength.magnitude + foreLength.magnitude) * s);
            BoneNudge.Nudge(ArmUtilities.TearBone(rig, p.Part), joint);
            if (!elbow)
            {
                BoneNudge.Stretch(upperSkin, upperLength, k);
                BoneNudge.Nudge(fore, upperLength * k);
            }
            BoneNudge.Stretch(foreSkin, foreLength, k);
            BoneNudge.Nudge(hand, joint + foreLength * k + (elbow ? Vector3.zero : upperLength * k));
        }

        void OnState(int sender, byte flags)
        {
            if (sender == ArmUtilities.LocalActor) return;
            Peer p;
            bool isNew = !peers.TryGetValue(sender, out p);
            if (isNew) { p = new Peer(); peers[sender] = p; LogManager.Info("actor " + sender + " runs MonkeRip"); }
            if (!isNew && p.Flags != flags) LogManager.Info("actor " + sender + " is now " + Describe(flags));
            p.Flags = flags;
        }

        void OnRip(int sender, int target, Part part)
        {
            if (target != ArmUtilities.LocalActor) return;
            float now = Time.time;
            string why = Refusal(sender, part, now);
            if (why != null) { LogManager.Info("refused rip of my " + part + " by actor " + sender + ": " + why); return; }
            Me.Lose(part, now);
            lastAccepted = now;
            LogManager.Info("my " + part + " was ripped by actor " + sender + ", now " + Describe(Me.Flags));
            if ((part == Part.Body || part == Part.Head) && GTPlayer.hasInstance && ArmUtilities.LocalRig != null)   // slumps with your own motion, no throw
                doll = Ragdoll.Begin(ArmUtilities.LocalRig, GTPlayer.Instance, GTPlayer.Instance.RigidbodyVelocity);
            Changed();
        }

        string Refusal(int sender, Part part, float now)
        {
            if (!peers.ContainsKey(sender)) return "not another MonkeRip player";
            if (now - lastAccepted < Cooldown) return "too soon after the last one";
            if (!Me.CanLose(part)) return "already gone";
            float seen;
            if (!handNear.TryGetValue(Key(sender, part), out seen)) return "their hand was never on it";
            if (now - seen > RipWindow) return "their hand left it " + (now - seen).ToString("F1") + " s ago";
            return null;
        }

        void Changed() => net.SendState(Me.Flags);

        static string Describe(byte f)
        {
            if ((f & BodyState.Halved) != 0) return "torn in half";
            if ((f & BodyState.Headless) != 0) return "headless";
            if (f == 0) return "whole";
            var missing = new List<string>();
            foreach (bool left in new[] { true, false })
                if (BodyState.ArmGone(f, left)) missing.Add("no " + (left ? "left" : "right") + " arm");
                else if (BodyState.HandGone(f, left)) missing.Add("no " + (left ? "left" : "right") + " forearm");
            return string.Join(", ", missing.ToArray());
        }

        public void Dispose()
        {
            Application.onBeforeRender -= DrawStretch;
            net.StateReceived -= OnState;
            net.RipReceived -= OnRip;
            net.RoomChanged -= OnRoomChanged;
            if (doll != null) doll.End();
            doll = null;
            HandHold.Release(true);
            HandHold.Release(false);
            BoneNudge.ReleaseAll();
            Wounds.ClearAll();
            Pieces.Clear();
            Hits.Instance = null;
            ArmUtilities.ShowAll();
            Instance = null;
        }
    }
}

using GorillaLocomotion;
using UnityEngine;

namespace MonkeRip
{
    // Punches and slams (GILLA's rules), on dummies only until networking. A fist on someone your other hand holds wounds
    // them; a swing with a free hand knocks a dummy over; a held dummy or piece hitting a wall or floor hard is a slam.
    public sealed class Hits
    {
        public static Hits Instance;

        readonly Vector3[] lastDrawn = new Vector3[2], lastReal = new Vector3[2], drawnV = new Vector3[2], realV = new Vector3[2], swing = new Vector3[2];
        readonly float[] heldPeak = new float[2], heldPeakAt = new float[2], freePeak = new float[2], freePeakAt = new float[2], swingPeak = new float[2], swingPeakAt = new float[2];
        readonly float[] lastPunch = { -10f, -10f }, lastSlam = { -10f, -10f }, freeSince = new float[2];
        readonly bool[] wasFist = new bool[2];
        bool primed;

        public Hits() { Instance = this; }

        // gripping: the grip is closed; holding: the hand holds something; heldActor: the player or dummy it holds, if any.
        public void Tick(VRRig mine, float now, float dt, bool[] gripping, bool[] holding, int?[] heldActor, Vector3[] real)
        {
            if (mine == null || dt <= 0f) return;
            float k = ArmUtilities.Scale(mine);
            Vector3 body = GTPlayer.hasInstance ? GTPlayer.Instance.RigidbodyVelocity : Vector3.zero;
            for (int h = 0; h < 2; h++)
            {
                Vector3 drawn = ArmUtilities.Hand(mine, h == 0);
                if (primed) { drawnV[h] = (drawn - lastDrawn[h]) / dt; realV[h] = (real[h] - lastReal[h]) / dt; }
                lastDrawn[h] = drawn;
                lastReal[h] = real[h];
            }
            if (!primed) { primed = true; return; }

            for (int h = 0; h < 2; h++)
            {
                int o = 1 - h;
                bool fist = gripping[h] && wasFist[h] && !holding[h];
                wasFist[h] = gripping[h];
                if (holding[h]) freeSince[h] = now;

                // Relative to the holding hand, so swinging both together is no punch.
                float rel = Blows.Speed(drawnV[h] - drawnV[o], realV[h] - realV[o]);
                heldPeak[h] = Blows.Peak(heldPeak[h], heldPeakAt[h], rel, now, out heldPeakAt[h]);
                // Relative to your body, so walking or falling is no swing.
                Vector3 own = (drawnV[h] - body).sqrMagnitude >= (realV[h] - body).sqrMagnitude ? drawnV[h] - body : realV[h] - body;
                freePeak[h] = Blows.Peak(freePeak[h], freePeakAt[h], own.magnitude, now, out freePeakAt[h]);
                if (freePeakAt[h] == now) swing[h] = own;
                swingPeak[h] = Blows.Peak(swingPeak[h], swingPeakAt[h], Blows.Speed(drawnV[h], realV[h]), now, out swingPeakAt[h]);

                if (now - lastPunch[h] < Settings.PunchGap) continue;
                int? victim = holding[o] ? heldActor[o] : null;
                ArmUtilities.Hit hit;
                if (fist && victim != null && Dummies.Is(victim.Value) && heldPeak[h] >= Settings.PunchSpeed * k
                    && Touches(victim.Value, lastDrawn[h], lastReal[h], k, out hit))
                {
                    Punched(h, victim.Value, hit, drawnV[h] - drawnV[o], heldPeak[h]);
                    continue;
                }
                // A closed fist too: an open hand reaching to grab knocked dummies over.
                if (!fist || now - freeSince[h] < Settings.FreeHandSeconds || freePeak[h] < Settings.FreePunchSpeed * k) continue;
                foreach (int actor in Dummies.Actors)
                {
                    if (actor == victim || !Touches(actor, lastDrawn[h], lastReal[h], k, out hit)) continue;
                    Knocked(h, actor, hit, swing[h], freePeak[h], mine, k);
                    break;
                }
            }
        }

        // The fist (drawn or real) within reach of any part still on.
        static bool Touches(int actor, Vector3 drawn, Vector3 real, float k, out ArmUtilities.Hit hit)
        {
            hit = default(ArmUtilities.Hit);
            VRRig rig = ArmUtilities.RigOf(actor);
            if (rig == null) return false;
            byte flags = Dummies.FlagsOf(actor);
            ArmUtilities.Hit a, b;
            bool ha = ArmUtilities.Nearest(drawn, rig, flags, out a), hb = ArmUtilities.Nearest(real, rig, flags, out b);
            if (!ha && !hb) return false;
            hit = !hb || (ha && a.Distance <= b.Distance) ? a : b;
            return hit.Distance < Settings.PunchReach * k;
        }

        void Punched(int h, int actor, ArmUtilities.Hit hit, Vector3 v, float speed)
        {
            lastPunch[h] = Time.time;
            heldPeak[h] = 0f;
            Vector3 dir = v.sqrMagnitude > 1e-6f ? v.normalized : (hit.Point - lastDrawn[h]).normalized;
            VRRig rig = ArmUtilities.RigOf(actor);
            Wounds.Hit(hit.Bone, hit.Point, -dir, Wounds.SizeOf(hit.Part), actor, hit.Part, rig.mainSkin.gameObject.layer);
            Blood.Burst(hit.Point, -dir, Mathf.Clamp(speed / (Settings.PunchSpeed * 2f), 0.5f, 1.5f), ArmUtilities.Scale(rig));
            Stains.Hit(rig, hit.Point, Settings.WoundStain * ArmUtilities.Scale(rig), 0.7f);
            Dummies.Push(actor, hit.Point, dir * (speed * Settings.PunchImpulse));
            Feel.Punched(h == 0, hit.Point);
            LogManager.Info((h == 0 ? "left" : "right") + " fist punched the " + hit.Shape + " of dummy " + actor + " at " + speed.ToString("F1") + " m/s");
        }

        void Knocked(int h, int actor, ArmUtilities.Hit hit, Vector3 swingV, float speed, VRRig mine, float k)
        {
            lastPunch[h] = Time.time;
            freePeak[h] = 0f;
            Vector3 v = Dummies.Knock(actor, swingV, hit.Point - mine.transform.position, k);
            Feel.Knocked(h == 0, hit.Point);
            LogManager.Info((h == 0 ? "left" : "right") + " hand knocked dummy " + actor + " (" + hit.Shape + ") with a " + speed.ToString("F1") + " m/s swing: now "
                + v.magnitude.ToString("F1") + " m/s");
        }

        // A dummy's or piece's body touching the world (Impact). A dummy hitting hard enough loses the part that hit, held or not
        // (a slam, a throw, a fall); a held thing hitting fast enough, a while after the grab, while the hand swings, is a slam.
        public void Bumped(Impact who, Collision c)
        {
            VRRig mine = ArmUtilities.LocalRig;
            if (mine == null || c.contactCount == 0) return;
            float k = ArmUtilities.Scale(mine), now = Time.time;
            ContactPoint p = c.GetContact(0);
            float into = Mathf.Abs(Vector3.Dot(c.relativeVelocity, p.normal));
            Land(who, p.point, into / k, now);
            if (who.Piece == null)
            {
                if (into > Settings.PoseLooseSpeed * k) Dummies.Loosen(who.Actor);
                Smash(who, p, into, c);
            }
            for (int h = 0; h < 2; h++)
            {
                bool left = h == 0;
                Rigidbody held = HandHold.Body(left);
                Impact mark = held != null ? held.GetComponent<Impact>() : null;
                if (mark == null || !mark.Same(who) || HandHold.HeldFor(left) < Settings.SlamAfter || now - lastSlam[h] < Settings.PunchGap) continue;
                // The hand must be swinging it (GILLA): a piece sliding into the hand after a tear and clipping a stool is no slam.
                if (swingPeak[h] < Settings.SlamSpeed * k || swingPeak[h] > Settings.SlamMaxSpeed * k) continue;
                if (into < Settings.SlamSpeed * k || into > Settings.SlamMaxSpeed * k) continue;
                lastSlam[h] = now;
                string what;
                if (who.Piece != null)
                {
                    Wounds.Hit(who.transform, p.point, p.normal, Settings.WoundTorso, 0, Part.Body, who.gameObject.layer);
                    what = "a piece";
                }
                else
                {
                    VRRig rig = ArmUtilities.RigOf(who.Actor);
                    ArmUtilities.Hit hit;
                    if (rig != null && ArmUtilities.Nearest(p.point, rig, Dummies.FlagsOf(who.Actor), out hit))
                        Wounds.Hit(hit.Bone, hit.Point, p.normal, Wounds.SizeOf(hit.Part) * 1.5f, who.Actor, hit.Part, rig.mainSkin.gameObject.layer);
                    what = "dummy " + who.Actor;
                }
                Feel.Slammed(p.point);
                Blood.Burst(p.point, p.normal, 1.3f, k);
                if (who.Piece != null) Stains.HitPiece(who.gameObject, p.point, Settings.WoundStain * 1.5f * k, 0.8f);
                else Stains.Hit(ArmUtilities.RigOf(who.Actor), p.point, Settings.WoundStain * 1.5f * k, 0.8f);
                LogManager.Info((left ? "left" : "right") + " hand slammed " + what + " into " + c.collider.name + " at " + into.ToString("F1") + " m/s");
                return;
            }
        }

        sealed class Run { public int Heard; public float Last = -10f; }
        readonly System.Collections.Generic.Dictionary<object, Run> runs = new System.Collections.Generic.Dictionary<object, Run>();

        // A thud per landing; a piece's linked parts, or a dummy's, share one count, so a flopping arm is not a drum roll.
        void Land(Impact who, Vector3 at, float into, float now)
        {
            object owner = who.Piece != null ? (object)who.Piece : who.Actor;
            Run run;
            if (!runs.TryGetValue(owner, out run)) runs[owner] = run = new Run();
            if (now - run.Last < Settings.LandGap) return;
            if (now - run.Last > Settings.LandRun) run.Heard = 0;
            float volume = Blows.LandVolume(into, run.Heard);
            if (volume <= 0f) return;
            run.Heard++;
            run.Last = now;
            Feel.Landed(at, volume);
        }

        static readonly System.Collections.Generic.Dictionary<int, float> lastSmash = new System.Collections.Generic.Dictionary<int, float>();

        // Only the world counts (a dummy hit its own torn arm at 9.6 m/s and lost a forearm), one part a landing.
        static void Smash(Impact who, ContactPoint p, float into, Collision c)
        {
            VRRig rig = ArmUtilities.RigOf(who.Actor);
            float last;
            if (Rip.Instance == null || rig == null || c.rigidbody != null || !Dummies.Settled(who.Actor)) return;
            if (lastSmash.TryGetValue(who.Actor, out last) && Time.time - last < Settings.ImpactGap) return;
            float speed = Blows.Landing(into, Dummies.VelocityOf(who.Actor), p.normal);
            Part? off = Blows.Breaks(who.Part, speed, ArmUtilities.Scale(rig));
            if (off == null || !BodyState.CanLose(Dummies.FlagsOf(who.Actor), off.Value))
            {
                if (into >= 0.6f * Settings.ImpactTear * ArmUtilities.Scale(rig))   // for tuning by feel
                    LogManager.Info("dummy " + who.Actor + "'s " + who.Part + " hit " + c.collider.name + " at " + into.ToString("F1") + " m/s (body " + speed.ToString("F1") + "): nothing came off");
                return;
            }
            lastSmash[who.Actor] = Time.time;
            LogManager.Info("dummy " + who.Actor + "'s " + who.Part + " hit " + c.collider.name + " at " + into.ToString("F1") + " m/s (body " + speed.ToString("F1") + "): " + off.Value + " came off");
            Rip.Instance.TearOff(who.Actor, off.Value, p.point, p.normal);
        }
    }

    // On every dummy and piece body: tells Hits when it hits the world. One owner per thing: a dummy's actor (and which of its
    // parts this body is) or a piece.
    public sealed class Impact : MonoBehaviour
    {
        public int Actor;
        public Part Part;
        public PieceLife Piece;

        public bool Same(Impact other) => other != null && (Piece != null ? Piece == other.Piece : other.Piece == null && Actor == other.Actor);

        void OnCollisionEnter(Collision c)
        {
            Impact other = c.rigidbody != null ? c.rigidbody.GetComponent<Impact>() : null;
            if (other != null && other.Same(this)) return;   // its own arm or head landing on it is no blow
            try { if (Hits.Instance != null) Hits.Instance.Bumped(this, c); }
            catch (System.Exception e) { LogManager.Error("slam: " + e.Message); }
        }
    }
}

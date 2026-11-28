using UnityEngine;

namespace MonkeRip
{
    // What a grab, a tear and a hit feel and sound like (pitches and volumes from GILLA).
    public static class Feel
    {
        public static void Grabbed(bool left, Vector3 at)
        {
            GorillaTagger.Instance.StartVibration(left, Settings.GrabTick, Settings.TickLength);
            Sounds.Play(Sounds.Kind.Grab, at, 0.7f, 0.94f, 1.08f);
        }

        // A loose piece taken off the floor, or set down.
        public static void PickedUp(bool left, Vector3 at)
        {
            GorillaTagger.Instance.StartVibration(left, Settings.GrabTick, Settings.TickLength);
            Sounds.Play(Sounds.Kind.Grab, at, 0.55f, 0.94f, 1.08f);
        }

        public static void PutDown(bool left, Vector3 at)
        {
            GorillaTagger.Instance.StartVibration(left, Settings.ReleaseTick, Settings.TickLength);
            Sounds.Play(Sounds.Kind.Grab, at, 0.5f, 0.85f, 0.95f);
        }

        // The second hand takes hold: stronger on the torso.
        public static void PullStarted(bool left, bool middle) =>
            GorillaTagger.Instance.StartVibration(left, middle ? Settings.MiddleTick : Settings.PullTick, middle ? Settings.MiddleTickLength : Settings.PullTickLength);

        // Every frame while pulling, straight to the controller: StartVibration starts a new repeating coroutine per call.
        public static void Strain(bool left, float amount)
        {
            var input = ControllerInputPoller.instance;
            if (input == null || amount < Settings.StrainBuzzFrom) return;
            var device = left ? input.leftControllerDevice : input.rightControllerDevice;
            device.SendHapticImpulse(0u, Mathf.Clamp01(amount * amount * Settings.StrainBuzz), Time.deltaTime * 2f);
        }

        // A limb comes off; pulled off, a wetter snap on top. A body or a head: three tear layers pitched down, and the splatter.
        public static void Torn(Vector3 at, Part part, bool pulled)
        {
            if (part == Part.Body || part == Part.Head)
            {
                Sounds.Play(Sounds.Kind.Tear, at, 1f, 0.62f, 0.72f, true);
                Sounds.Play(Sounds.Kind.Tear, at, 0.9f, 0.85f, 1f, true);
                Sounds.Play(Sounds.Kind.Tear, at, 0.8f, 0.8f, 0.9f, true);
                Sounds.Play(Sounds.Kind.Splatter, at, 1f, 0.9f, 1.05f, true);
                return;
            }
            Sounds.Play(Sounds.Kind.Tear, at, 1f, 0.9f, 1.08f, true);
            if (pulled) Sounds.Play(Sounds.Kind.Snap, at, 0.75f, 1.15f, 1.35f, true);
        }

        // A fist on someone the other hand holds: strong on the fist, half on the holding hand (GILLA).
        public static void Punched(bool left, Vector3 at)
        {
            GorillaTagger.Instance.StartVibration(left, Settings.PunchPulse, Settings.PunchPulseLength);
            GorillaTagger.Instance.StartVibration(!left, Settings.PunchHoldPulse, Settings.PunchHoldLength);
            Hit(at, 0.9f);
        }

        public static void Knocked(bool left, Vector3 at)
        {
            GorillaTagger.Instance.StartVibration(left, Settings.PunchPulse, Settings.PunchPulseLength);
            Hit(at, 0.8f);
        }

        // A held thing swung into a wall or floor: the punch with a heavy layer under it.
        public static void Slammed(Vector3 at)
        {
            GorillaTagger.Instance.StartVibration(true, Settings.SlamPulse, Settings.SlamPulseLength);
            GorillaTagger.Instance.StartVibration(false, Settings.SlamPulse, Settings.SlamPulseLength);
            Hit(at, 1f);
            Sounds.Play(Sounds.Kind.Thud, at, 1f, 0.7f, 0.8f, true);
        }

        // A thud and a wet smack.
        static void Hit(Vector3 at, float volume)
        {
            Sounds.Play(Sounds.Kind.Punch, at, volume, 0.93f, 1.07f, true);
            Sounds.Play(Sounds.Kind.Splat, at, volume * 0.5f, 0.93f, 1.07f, true);
        }

        // A dummy or piece landing; volume from Landing.Volume, so a light touch is silent.
        public static void Landed(Vector3 at, float volume) => Sounds.Play(Sounds.Kind.Thud, at, volume, 0.9f, 1.1f);

        public static void TearPulse(bool left) => GorillaTagger.Instance.StartVibration(left, Settings.TearPulse, Settings.TearPulseLength);

        public static void Released(bool left) => GorillaTagger.Instance.StartVibration(left, Settings.ReleaseTick, Settings.TickLength);
    }
}

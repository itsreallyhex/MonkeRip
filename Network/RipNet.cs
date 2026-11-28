using System;
using System.Collections.Generic;
using UnityEngine;

namespace MonkeRip
{
    // The game's event channel, kept as quiet as it can be: one hello per room (only if someone is there to hear it), a modded
    // player answers that sender alone, and after that only state changes and rips go out, to known MonkeRip players only.
    // Players without the mod hear the one hello and nothing else. No game code reads or reports this code (checked in the game's code).
    public sealed class RipNet : IDisposable
    {
        public const byte Code = 163;   // the game uses 0-14, 100-106, 176, 177, 180, 186, 199 and 255; Photon reserves 200 and up
        const float HelloDelay = 1f;    // the room's player list settles after the join

        public event Action<int, byte> StateReceived;
        public event Action<int, int, Part> RipReceived;
        public event Action RoomChanged;

        readonly HashSet<int> known = new HashSet<int>();
        bool subscribed, helloDone;
        string room;
        float helloAt;
        byte flags;
        int bad;

        public static bool InRoom => NetworkSystem.Instance != null && NetworkSystem.Instance.InRoom;

        public void Tick(byte current)
        {
            flags = current;
            Subscribe();
            var net = NetworkSystem.Instance;
            string now = net != null && net.InRoom ? net.RoomName : null;
            if (now != room)
            {
                room = now;
                known.Clear();
                helloDone = false;
                helloAt = Time.time + HelloDelay;
                RoomChanged?.Invoke();
            }
            if (now == null || helloDone || Time.time < helloAt) return;
            helloDone = true;
            // Joined alone: say nothing; whoever joins later with the mod says hello first.
            if (net.RoomPlayerCount > 1) Raise(Wire.Hello(flags), null);
        }

        public void SendState(byte current)
        {
            flags = current;
            if (known.Count > 0) Raise(Wire.State(flags), new List<int>(known).ToArray());
        }

        // To the victim, and to yourself so ripping yourself takes the same path.
        public void SendRip(int target, Part part)
        {
            int me = ArmUtilities.LocalActor;
            Raise(Wire.Rip(target, part), target == me ? new[] { me } : new[] { target, me });
        }

        // to: those actors only, or null for everyone else in the room.
        void Raise(byte[] payload, int[] to)
        {
            var net = NetworkSystem.Instance;
            if (net == null || !net.InRoom) return;
            var opts = new NetEventOptions { Reciever = NetEventOptions.RecieverTarget.others, TargetActors = to };
            try
            {
                // The game runs on PUN, where the NetworkSystem raise methods are empty.
                NetworkSystemRaiseEvent.RaiseEvent(Code, payload, opts, true);
            }
            catch (Exception e)
            {
                LogManager.Warn("send failed: " + e.GetType().Name + ": " + e.Message);
            }
        }

        void Subscribe()
        {
            if (subscribed || NetworkSystem.Instance == null) return;
            NetworkSystem.Instance.OnRaiseEvent += OnEvent;
            subscribed = true;
        }

        void OnEvent(byte code, object data, int sender)
        {
            if (code != Code) return;
            byte kind, f; int target; Part part;
            if (!Wire.TryRead(data, out kind, out f, out target, out part))
            {
                if (++bad <= 3) LogManager.Warn("bad message from actor " + sender + ", ignored");
                return;
            }
            if (kind == Wire.KindRip) { RipReceived?.Invoke(sender, target, part); return; }
            if (sender == ArmUtilities.LocalActor) return;
            known.Add(sender);
            StateReceived?.Invoke(sender, f);
            if (kind == Wire.KindHello) Raise(Wire.State(flags), new[] { sender });
        }

        public void Dispose()
        {
            if (subscribed && NetworkSystem.Instance != null) NetworkSystem.Instance.OnRaiseEvent -= OnEvent;
            subscribed = false;
        }
    }
}

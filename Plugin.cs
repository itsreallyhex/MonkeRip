using System;
using BepInEx;

namespace MonkeRip
{
    [BepInPlugin(PluginInfo.GUID, PluginInfo.NAME, PluginInfo.Version)]
    public class Plugin : BaseUnityPlugin
    {
        public static Plugin Instance { get; private set; }
        public static bool LoseHandPush => Instance != null && Instance.loseHandPush.Value;

        BepInEx.Configuration.ConfigEntry<bool> loseHandPush;
        RipNet net;
        Rip rip;

        void Awake()
        {
            Instance = this;
            LogManager.Init(Logger);
            loseHandPush = Config.Bind("Body", "LoseHandPush", true, "A ripped-off arm's hand can no longer push you around.");
            PatchHandler.PatchAll();
            GorillaTagger.OnPlayerSpawned(OnReady);
        }

        void Start() => Beacon.Core.Load(PluginInfo.NAME);

        void OnDestroy()
        {
            Dummies.Clear();
            Placer.Dispose();
            Menu.Dispose();
            Sounds.Clear();   // its voices outlive scene loads, so a reload would leave them behind
            Blood.Clear();
            Splats.Clear();
            Stains.ClearAll();
            rip?.Dispose();
            net?.Dispose();
            Looks.Unload();
            PatchHandler.UnpatchAll();
        }

        // The game does not catch errors here: one would stop its own player setup.
        void OnReady()
        {
            try
            {
                net = new RipNet();
                rip = new Rip(net);
                Blood.Warm();
                Menu.Warm();
                LogManager.Info(PluginInfo.NAME + " " + PluginInfo.Version + " ready");
            }
            catch (Exception e)
            {
                LogManager.Error(e.ToString());
            }
        }

        void Update()
        {
            if (rip == null || !GorillaTagger.hasInstance) return;
            Dummies.Tick();
            Menu.Tick();
            Placer.Tick();
            rip.Tick();
            Blood.Tick();
        }

        void FixedUpdate()
        {
            HandHold.FixedTick();
            Ground.Tick();
            Dummies.FixedTick();
        }

        void LateUpdate()
        {
            if (rip == null) return;
            Dummies.LateTick();
            rip.LateTick();
            Splats.Tick();
            Stains.Tick();
        }
    }
}

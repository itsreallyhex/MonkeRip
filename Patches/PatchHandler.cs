using System;
using System.Linq;
using System.Reflection;
using HarmonyLib;

namespace MonkeRip
{
    public static class PatchHandler
    {
        static Harmony harmony;

        // Patches each class on its own, so a game update breaks one patch and not the whole mod.
        public static void PatchAll()
        {
            harmony = new Harmony(PluginInfo.GUID);
            int failed = 0;
            foreach (Type type in LoadableTypes())
            {
                try
                {
                    if (type.GetCustomAttributes(typeof(HarmonyPatch), false).Length > 0)
                        harmony.CreateClassProcessor(type).Patch();
                }
                catch (Exception e)
                {
                    failed++;
                    LogManager.Error("Patch failed: " + type.Name + ": " + e);
                }
            }
            LogManager.Info("Patches done, " + failed + " failed");
        }

        public static void UnpatchAll() => harmony?.UnpatchSelf();

        static Type[] LoadableTypes()
        {
            try { return Assembly.GetExecutingAssembly().GetTypes(); }
            catch (ReflectionTypeLoadException e) { return e.Types.Where(t => t != null).ToArray(); }
        }
    }
}

using System.Reflection;
using HarmonyLib;

namespace MonkeRip
{
    // The game ignores a hand whose controller is not valid (isColliding &= LeftValid), so a ripped arm cannot push.
    // ConnectedControllerHandler is internal, so it is found by name.
    [HarmonyPatch]
    static class LeftValidPatch
    {
        static MethodBase TargetMethod() => AccessTools.PropertyGetter(AccessTools.TypeByName("ConnectedControllerHandler"), "LeftValid");

        static void Postfix(ref bool __result)
        {
            if (Plugin.LoseHandPush && Rip.Instance != null && Rip.Instance.LeftGone) __result = false;
        }
    }
}

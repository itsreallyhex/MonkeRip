using System.Reflection;
using HarmonyLib;

namespace MonkeRip
{
    [HarmonyPatch]
    static class RightValidPatch
    {
        static MethodBase TargetMethod() => AccessTools.PropertyGetter(AccessTools.TypeByName("ConnectedControllerHandler"), "RightValid");

        static void Postfix(ref bool __result)
        {
            if (Plugin.LoseHandPush && Rip.Instance != null && Rip.Instance.RightGone) __result = false;
        }
    }
}

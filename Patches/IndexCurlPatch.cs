using HarmonyLib;
using UnityEngine.XR;

namespace MonkeRip
{
    // Your index finger stays curled while you hold someone; the game sets it from the trigger each frame. Your screen only:
    // others see your real buttons.
    [HarmonyPatch(typeof(VRMapIndex), nameof(VRMapIndex.MapMyFinger))]
    static class IndexCurlPatch
    {
        static void Postfix(VRMapIndex __instance, float lerpValue)
        {
            if (Rip.Instance == null || !Rip.Instance.Holding(__instance.vrTargetNode == XRNode.LeftHand) || __instance.calcT >= Settings.IndexCurl) return;
            __instance.calcT = Settings.IndexCurl;
            __instance.LerpFinger(lerpValue, false);
        }
    }
}

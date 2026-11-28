using HarmonyLib;
using UnityEngine.XR;

namespace MonkeRip
{
    // Your thumb stays folded while you hold someone; the game sets it from the face buttons each frame.
    [HarmonyPatch(typeof(VRMapThumb), nameof(VRMapThumb.MapMyFinger))]
    static class ThumbCurlPatch
    {
        static void Postfix(VRMapThumb __instance, float lerpValue)
        {
            if (Rip.Instance == null || !Rip.Instance.Holding(__instance.vrTargetNode == XRNode.LeftHand) || __instance.calcT >= Settings.ThumbCurl) return;
            __instance.calcT = Settings.ThumbCurl;
            __instance.LerpFinger(lerpValue, false);
        }
    }
}

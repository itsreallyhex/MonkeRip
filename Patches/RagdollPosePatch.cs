using HarmonyLib;

namespace MonkeRip
{
    // After the game poses the avatar, so the ragdoll's pose is the one drawn and sent.
    [HarmonyPatch(typeof(VRRig), nameof(VRRig.PostTick))]
    static class RagdollPosePatch
    {
        static void Postfix(VRRig __instance)
        {
            if (Ragdoll.Active != null && __instance.isOfflineVRRig) Ragdoll.Active.Pose(__instance);
        }
    }
}

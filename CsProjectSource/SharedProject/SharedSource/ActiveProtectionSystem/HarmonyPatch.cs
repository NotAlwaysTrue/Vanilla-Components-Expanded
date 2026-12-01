using Barotrauma;
using Barotrauma.Items.Components;

namespace VCE_APS
{
    [HarmonyPatch]
    internal static class APSPatches
    {
        [HarmonyPatch(typeof(Projectile), nameof(Projectile.Use), typeof(Character), typeof(float)), HarmonyPostfix]
        static void ProjectileUsePostfix(Projectile __instance, bool __result)
        {
            if (__result && !__instance.Hitscan)
            {
                ActiveProtectionSystem.TrackLaunch(__instance);
            }
        }

        [HarmonyPatch(typeof(Throwable), nameof(Throwable.Update)), HarmonyPrefix]
        static void ThrowableUpdatePrefix(bool ___midAir, out bool __state)
        {
            __state = ___midAir;
        }

        [HarmonyPatch(typeof(Throwable), nameof(Throwable.Update)), HarmonyPostfix]
        static void ThrowableUpdatePostfix(Throwable __instance, bool ___midAir, bool __state)
        {
            if (___midAir && !__state)
            {
                ActiveProtectionSystem.TrackLaunch(__instance);
            }
        }

        [HarmonyPatch(typeof(Item), nameof(Item.Remove)), HarmonyPostfix]
        static void ItemRemovePostfix(Item __instance)
        {
            ActiveProtectionSystem.Untrack(__instance);
        }
    }

    internal static class APSHooks
    {
        public static void OnRoundEnded(GameSession gameSession)
        {
            ActiveProtectionSystem.ClearTrackedFlights();
        }
    }
}

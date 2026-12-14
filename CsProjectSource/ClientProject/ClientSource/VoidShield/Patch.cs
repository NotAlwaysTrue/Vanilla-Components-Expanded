using Barotrauma.Items.Components;
using Microsoft.Xna.Framework.Graphics;

namespace VCE_VoidShield
{
    [HarmonyPatch(typeof(Item), nameof(Item.DrawDecorativeSprites))]
    internal static class Item_DrawDecorativeSprites_Patch
    {
        private static void Postfix(Item __instance, SpriteBatch spriteBatch, Color? overrideColor)
        {
            if (__instance.Container == null || Screen.Selected is SubEditorScreen) { return; }
            if (__instance.GetComponent<VoidShield>() is not { AlwaysDraw: true, ShieldActive: true } shield) { return; }
            if (!VoidShield.ContainerDrawsItsContents(__instance)) { return; }
            shield.DrawSprite(spriteBatch, overrideColor);
            if (GameMain.DebugDraw)
            {
                shield.DebugDrawCollider(spriteBatch);
            }
        }
    }

    [HarmonyPatch(typeof(Item), nameof(Item.IsVisible))]
    internal static class Item_IsVisible_Patch
    {
        private static void Postfix(Item __instance, ref bool __result)
        {
            if (__result) { return; }
            if (__instance.GetComponent<VoidShield>() is not { AlwaysDraw: true, ShieldActive: true }) { return; }

            if (__instance.Container == null || VoidShield.ContainerDrawsItsContents(__instance)) { return; }

            __result = true;
        }
    }
}

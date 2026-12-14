using Barotrauma.Items.Components;
using System.Reflection.Emit;

namespace VCE_VoidShield;

[HarmonyPatch(typeof(Projectile), nameof(Projectile.DoHitscan))]
internal static class Projectile_DoHitscan_Patch
{
    internal static bool Intercept(Projectile projectile, Projectile.HitscanResult hit)
    {
        if (hit.Fixture.Body.UserData is not VoidShield { ShieldActive: true } shield) { return false; }
        shield.Item.ApplyStatusEffects(ActionType.OnUse, 1f, projectile.User);
        return true;
    }

    private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions, ILGenerator generator)
    {
        var code = instructions.ToList();
        var updateMethod = AccessTools.Method(typeof(Item), nameof(Item.UpdateTransform));
        int update = code.FindIndex(op => op.Calls(updateMethod));
        var fixture = AccessTools.Field(typeof(Projectile.HitscanResult), nameof(Projectile.HitscanResult.Fixture));
        int load = code.FindIndex(update + 1, op => op.LoadsField(fixture)) - 1;
        // Exit the sorted hit loop and let vanilla clean up the spent round. Its loop index is
        // unrelated to MaxTargetsToHit, and changing that index skips or repeats arbitrary hits.
        int loop = code.FindIndex(update + 1, op => op.opcode == OpCodes.Blt || op.opcode == OpCodes.Blt_S);
        if (update < 0 || load <= update || loop <= load || !code[load].IsLdloc())
            throw new InvalidOperationException("VCE could not locate the Projectile.DoHitscan hit loop.");

        var done = generator.DefineLabel();
        code[loop + 1].labels.Add(done);
        code.InsertRange(update + 1, [
            new CodeInstruction(OpCodes.Ldarg_0),
            new CodeInstruction(code[load].opcode, code[load].operand),
            CodeInstruction.Call(typeof(Projectile_DoHitscan_Patch), nameof(Intercept)),
            new CodeInstruction(OpCodes.Brtrue, done)
        ]);
        return code;
    }
}

[HarmonyPatch(typeof(ItemContainer), nameof(ItemContainer.SetContainedItemPositions))]
internal static class ItemContainer_SetContainedItemPositions_Patch
{
    private static void Postfix(ItemContainer __instance)
    {
        foreach (var entry in __instance.containedItems)
        {
            if (entry.Item.GetComponent<VoidShield>() is not { } shield) { continue; }
            float degrees = entry.Rotation != 0 ? entry.Rotation : __instance.ItemRotation;
            shield.CaptureContainerOffset(__instance.Item, degrees);
        }
    }
}

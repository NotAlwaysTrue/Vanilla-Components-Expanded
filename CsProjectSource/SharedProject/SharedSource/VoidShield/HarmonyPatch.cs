using Barotrauma.Items.Components;
using System.Reflection.Emit;

namespace VCE_VoidShield;

[HarmonyPatch(typeof(Projectile), nameof(Projectile.DoHitscan))]
internal static class Projectile_DoHitscan_Patch
{
    internal static bool Intercept(Projectile projectile, Projectile.HitscanResult hit)
    {
        if (hit.Fixture.Body.UserData is not VoidShield { ShieldActive: true } shield) { return false; }
        shield.Intercept(projectile.User);
        return true;
    }

    internal static Vector2 WorldPoint(Projectile.HitscanResult hit) =>
        FarseerPhysics.ConvertUnits.ToDisplayUnits(hit.Point) + (hit.Submarine?.Position ?? Vector2.Zero);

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
        List<CodeInstruction> check = [
            new CodeInstruction(OpCodes.Ldarg_0),
            new CodeInstruction(code[load].opcode, code[load].operand),
            CodeInstruction.Call(typeof(Projectile_DoHitscan_Patch), nameof(Intercept))
        ];
#if CLIENT
        // The spent-round cleanup draws a full-length miss tracer. Replace its endpoint
        // only on interception, without counting a hit or skipping vanilla cleanup.
        var launch = AccessTools.Method(typeof(Projectile), nameof(Projectile.LaunchProjSpecific));
        int end = code.FindLastIndex(op => op.Calls(launch)) - 1;
        if (end <= loop || !code[end].IsLdloc())
            throw new InvalidOperationException("VCE could not locate the Projectile.DoHitscan tracer endpoint.");
        var resume = generator.DefineLabel();
        code[update + 1].labels.Add(resume);
        check.Add(new CodeInstruction(OpCodes.Brfalse, resume));
        check.Add(new CodeInstruction(code[load].opcode, code[load].operand));
        check.Add(CodeInstruction.Call(typeof(Projectile_DoHitscan_Patch), nameof(WorldPoint)));
        check.Add(code[end].operand is LocalBuilder endpoint
            ? new CodeInstruction(OpCodes.Stloc, endpoint)
            : CodeInstruction.StoreLocal(code[end].LocalIndex()));
        check.Add(new CodeInstruction(OpCodes.Br, done));
#else
        check.Add(new CodeInstruction(OpCodes.Brtrue, done));
#endif
        code.InsertRange(update + 1, check);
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

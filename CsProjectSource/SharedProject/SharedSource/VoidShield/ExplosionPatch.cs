using Barotrauma.Items.Components;
using System.Reflection.Emit;
using Label = System.Reflection.Emit.Label;

namespace VCE_VoidShield;

[HarmonyPatch(typeof(Explosion), nameof(Explosion.Explode))]
internal static class ExplosionPatch
{
    private sealed class Blast(Vector2 origin, Character? attacker)
    {
        // Farseer reports entry surfaces only. An explosion inside a shield must still
        // trigger it and can only reach targets inside the same volume.
        private readonly List<VoidShield>? containing = VoidShield.Containing(origin);
        private HashSet<VoidShield>? intercepted;

        internal bool Blocked(Vector2 target)
        {
            if (containing != null)
            {
                foreach (var boundary in containing)
                {
                    if (!boundary.ContainsWorldPoint(target)) { return true; }
                }
            }
            if (VoidShield.FindFirst(origin, target, containing) is not { } shield) { return false; }
            (intercepted ??= []).Add(shield);
            return true;
        }

        internal void NotifyShields()
        {
            if (containing != null)
            {
                foreach (var shield in containing) { shield.Intercept(attacker); }
            }
            if (intercepted != null)
            {
                foreach (var shield in intercepted) { shield.Intercept(attacker); }
            }
        }
    }

    // A status effect can start another explosion while the outer blast is still being resolved.
    [ThreadStatic] private static Blast? current;

    private static void Prefix(Vector2 worldPosition, Entity? damageSource, Character? attacker, out Blast? __state)
    {
        __state = current;
        if (!VoidShield.AnyActive) { current = null; return; }
        if (attacker == null && damageSource is Item item)
        {
            attacker = item.GetComponent<Projectile>()?.User ?? item.GetComponent<MeleeWeapon>()?.User;
        }
        current = new Blast(worldPosition, attacker);
    }

    private static void Finalizer(Blast? __state, Exception? __exception)
    {
        var completed = current;
        current = __state;
        // Delay OnUse until vanilla finishes iterating its lists. One charge covers the whole blast.
        if (__exception == null) { completed?.NotifyShields(); }
    }

    internal static bool Blocked(Vector2 target) => current?.Blocked(target) == true;

    private static bool ExposedToEmp(Powered target) => target.VulnerableToEMP && !Blocked(target.Item.WorldPosition);

    private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions, ILGenerator generator)
    {
        var code = instructions.ToList();
        var vulnerable = AccessTools.PropertyGetter(typeof(Powered), nameof(Powered.VulnerableToEMP));
        int emp = code.FindIndex(op => op.Calls(vulnerable));
        if (emp < 0) { throw new InvalidOperationException("VCE could not locate the explosion EMP filter."); }
        code[emp].opcode = OpCodes.Call;
        code[emp].operand = AccessTools.Method(typeof(ExplosionPatch), nameof(ExposedToEmp));

        // Reuse the out-of-range continue branch after subtracting the item's extent, before
        // fire effects, damage and impulse. Leave the independent item repair loop untouched.
        var extent = AccessTools.Method(typeof(PhysicsBody), nameof(PhysicsBody.GetMaxExtent));
        var position = AccessTools.PropertyGetter(typeof(Entity), nameof(Entity.WorldPosition));
        int size = code.FindIndex(op => op.Calls(extent));
        int get = size < 0 ? -1 : code.FindLastIndex(size, op => op.Calls(position));
        int skip = code.FindIndex(size + 1, op => op.opcode == OpCodes.Bgt || op.opcode == OpCodes.Bgt_S);
        if (get < 0 || skip < 0 || code[skip].operand is not Label next)
        {
            throw new InvalidOperationException("VCE could not locate the explosion item range check.");
        }

        var worldPosition = generator.DeclareLocal(typeof(Vector2));
        code.InsertRange(skip + 1, [
            new CodeInstruction(OpCodes.Ldloc, worldPosition),
            CodeInstruction.Call(typeof(ExplosionPatch), nameof(Blocked)),
            new CodeInstruction(OpCodes.Brtrue, next)
        ]);
        code.InsertRange(get + 1, [new CodeInstruction(OpCodes.Dup), new CodeInstruction(OpCodes.Stloc, worldPosition)]);
        return code;
    }

    internal static bool SectionBlocked(Structure structure, int index, float damage) =>
        current != null && damage > 0f && Blocked(structure.SectionPosition(index, world: true));
}

[HarmonyPatch(typeof(Explosion), nameof(Explosion.DamageCharacters))]
internal static class ExplosionLimbPatch
{
    // Keep covered limbs in the original divisor. Removing them would redistribute their damage
    // onto exposed limbs. Skip them only when vanilla retrieves the factor to apply the attack.
    private static bool TryExposedLimb(Dictionary<Limb, float> factors, Limb limb, out float factor) =>
        factors.TryGetValue(limb, out factor) && !ExplosionPatch.Blocked(limb.WorldPosition);

    private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
    {
        var code = instructions.ToList();
        var lookup = AccessTools.Method(typeof(Dictionary<Limb, float>), nameof(Dictionary<Limb, float>.TryGetValue));
        int first = code.FindIndex(op => op.Calls(lookup));
        if (first < 0) { throw new InvalidOperationException("VCE could not locate the explosion limb lookup."); }
        code[first].opcode = OpCodes.Call;
        code[first].operand = AccessTools.Method(typeof(ExplosionLimbPatch), nameof(TryExposedLimb));
        return code;
    }
}

[HarmonyPatch(typeof(Explosion), nameof(Explosion.RangedStructureDamage))]
internal static class ExplosionStructurePatch
{
    private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
    {
        var code = instructions.ToList();
        var damage = AccessTools.Method(typeof(Structure), nameof(Structure.AddDamage),
            [typeof(int), typeof(float), typeof(Character), typeof(bool), typeof(bool)]);
        int add = code.FindIndex(op => op.Calls(damage));
        int skip = add < 0 ? -1 : code.FindLastIndex(add, op => op.opcode == OpCodes.Ble || op.opcode == OpCodes.Ble_S);
        if (skip < 0 || code[skip].operand is not Label next || !code[skip + 1].IsLdloc() || !code[skip + 2].IsLdloc())
        {
            throw new InvalidOperationException("VCE could not locate the explosion structure section filter.");
        }

        // Skip both AddDamage and the damagedStructures entry for a covered section.
        code.InsertRange(skip + 1, [
            code[skip + 1].Clone(), code[skip + 2].Clone(), new CodeInstruction(OpCodes.Ldarg_2),
            CodeInstruction.Call(typeof(ExplosionPatch), nameof(ExplosionPatch.SectionBlocked)),
            new CodeInstruction(OpCodes.Brtrue, next)
        ]);
        return code;
    }
}

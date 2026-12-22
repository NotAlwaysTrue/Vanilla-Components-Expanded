using Barotrauma.Items.Components;
using FarseerPhysics;
using FarseerPhysics.Dynamics;
using FarseerPhysics.Dynamics.Contacts;
using System.Runtime.CompilerServices;

namespace VCE_VoidShield;

[HarmonyPatch(typeof(MeleeWeapon))]
internal static class ShieldMeleePatch
{
    private sealed class Swing
    {
        public readonly Dictionary<Fixture, VoidShield> Blocked = new();
        public readonly HashSet<VoidShield> Triggered = new();
    }

    private static readonly ConditionalWeakTable<MeleeWeapon, Swing> Swings = new();

    internal static void ClearSwings() => Swings.Clear();

    [HarmonyPrefix, HarmonyPatch(nameof(MeleeWeapon.OnCollision))]
    private static void BeforeContact(MeleeWeapon __instance, out int __state)
        => __state = __instance.impactQueue.Count;

    [HarmonyPostfix, HarmonyPatch(nameof(MeleeWeapon.OnCollision))]
    private static void AfterContact(MeleeWeapon __instance, Fixture f2, Contact contact, int __state)
    {
        // Vanilla can accept a physics contact without queuing damage (sensors, repeated hits).
        if (!VoidShield.AnyActive || __instance.impactQueue.Count <= __state ||
            __instance.User is not { Removed: false } user) { return; }

        contact.GetWorldManifold(out _, out var points);
        Vector2 hit = ConvertUnits.ToDisplayUnits(points[0]) + (user.Submarine?.Position ?? Vector2.Zero);
        if (VoidShield.FindFirst(user.AnimController.AimSourceWorldPos, hit) is { } shield)
        {
            Swings.GetOrCreateValue(__instance).Blocked[f2] = shield;
        }
    }

    [HarmonyPrefix, HarmonyPatch(nameof(MeleeWeapon.HandleImpact))]
    private static bool HandleImpact(MeleeWeapon __instance, Fixture targetFixture)
    {
        // The physics world is unlocked here. Preserve other, unobstructed hits of a multi-target swing.
        if (!Swings.TryGetValue(__instance, out var swing) ||
            !swing.Blocked.TryGetValue(targetFixture, out var shield) ||
            __instance.User is not { Removed: false } user) { return true; }

        if (swing.Triggered.Add(shield) && !shield.Item.Removed) { shield.Intercept(user); }
        return false;
    }

    [HarmonyPostfix, HarmonyPatch(nameof(MeleeWeapon.RestoreCollision))]
    private static void EndSwing(MeleeWeapon __instance) => Swings.Remove(__instance);
}

[HarmonyPatch(typeof(Limb), nameof(Limb.ExecuteAttack))]
internal static class ShieldLimbAttackPatch
{
    private static bool Prefix(Limb __instance, IDamageable? damageTarget, Limb? targetLimb, ref AttackResult attackResult)
    {
        if (!VoidShield.AnyActive || __instance.attack is not { Ranged: false } attack ||
            damageTarget == null || damageTarget is Item { Prefab.DamagedByMonsters: false }) { return true; }

        Vector2 target = damageTarget is Character && targetLimb != null
            ? targetLimb.WorldPosition : damageTarget.WorldPosition;
        if (damageTarget is Structure wall)
        {
            int section = wall.FindSectionIndex(__instance.WorldPosition, world: true, clamp: true);
            if (section >= 0) { target = wall.SectionPosition(section, world: true); }
        }

        // A contact attack can have its striking limb already through the shield.
        var user = __instance.character;
        var shield = VoidShield.FindFirst(user.WorldPosition, __instance.WorldPosition)
                     ?? VoidShield.FindFirst(__instance.WorldPosition, target);
        if (shield == null) { return true; }

        attackResult = default;
        attack.ResetAttackTimer();
        attack.SetCoolDown(!user.IsPlayer);
        shield.Intercept(user);
        return false;
    }
}

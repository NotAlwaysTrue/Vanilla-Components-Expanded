using HarmonyLib;
using Barotrauma.Items.Components;
using System.Reflection;
using System.Reflection.Emit;

namespace VCE_VirtualizedMagazine
{
    [HarmonyPatch(typeof(Inventory.ItemSlot), nameof(Inventory.ItemSlot.CanBePut))]
    internal static class VirtualizedMagazineStackPatch
    {
        private static void Prefix(Inventory.ItemSlot __instance, Item item, ref bool ignoreCondition)
        {
            if (!ignoreCondition && __instance.Items.Count > 0 && item != null &&
                __instance.Items[0].Prefab == item.Prefab && item.GetComponent<VirtualizedMagazine>() != null)
            {
                ignoreCondition = true;
            }
        }
    }

    [HarmonyPatch(typeof(RangedWeapon), nameof(RangedWeapon.IsSuitableProjectile))]
    internal static class VirtualizedSourcePatch
    {
        private static bool Prefix(Projectile __0, ref bool __result)
        {
            if (__0 is not VirtualizedProjectile proxy || proxy.Magazine is not { } magazine) { return true; }
            if (magazine.LoadedCount == 0)
            {
                __result = false;
                return false;
            }
            proxy.EnsureProjectileData(magazine.TopIdentifier);
            return true;
        }
    }

    [HarmonyPatch]
    public static class RangedWeaponPatch
    {
        private static readonly MethodInfo DispatchMethod =
            AccessTools.Method(typeof(ProjectileShootDispatcher),
                               nameof(ProjectileShootDispatcher.DispatchShoot));

        private static readonly Type[] UseParamTypes = { typeof(float), typeof(Character) };

        private static IEnumerable<MethodBase> TargetMethods() => CollectUseMethods();

        private static IEnumerable<MethodBase> CollectUseMethods()
        {
            var baseType = typeof(RangedWeapon);

            MethodInfo baseUse = baseType.GetMethod(nameof(RangedWeapon.Use),
                BindingFlags.Public | BindingFlags.Instance, null, UseParamTypes, null);
            if (baseUse != null) { yield return baseUse; }

            foreach (Assembly assembly in AppDomain.CurrentDomain.GetAssemblies())
            {
                if (assembly.IsDynamic) { continue; }

                Type[] types;
                try
                {
                    types = assembly.GetTypes();
                }
                catch (ReflectionTypeLoadException e)
                {
                    types = e.Types.Where(t => t != null).ToArray();
                }
                catch
                {
                    continue;
                }

                foreach (Type type in types)
                {
                    if (type == null || type == baseType || type.IsAbstract || type.IsInterface) { continue; }
                    if (!baseType.IsAssignableFrom(type)) { continue; }

                    MethodInfo use;
                    try
                    {
                        use = type.GetMethod(nameof(RangedWeapon.Use),
                            BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.DeclaredOnly,
                            null, UseParamTypes, null);
                    }
                    catch
                    {
                        continue;
                    }

                    if (use == null || use.IsAbstract) { continue; }
                    yield return use;
                }
            }
        }

        private static void FinishShot(Item weapon, Item round)
        {
            if (round.GetComponent<VirtualizedProjectile>()?.Magazine is { } magazine)
            {
                magazine.Use(1f);
                return;
            }
            weapon.RemoveContained(round);
        }

        [HarmonyTranspiler]
        static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions, MethodBase __originalMethod)
        {
            var matcher = new CodeMatcher(instructions);
            var shootMethod = AccessTools.Method(typeof(Projectile), nameof(Projectile.Shoot));

            matcher.MatchStartForward(
                new CodeMatch(OpCodes.Callvirt, shootMethod));

            if (!matcher.IsValid)
            {
                //subclass overrides may call the non-virtual method with 'call' instead of 'callvirt'
                matcher.Start();
                matcher.MatchStartForward(new CodeMatch(OpCodes.Call, shootMethod));
            }

            if (!matcher.IsValid) { return instructions; }

            matcher.Set(OpCodes.Call, DispatchMethod);

            // Vanilla removes the projectile after Shoot. Keep the reusable item in its
            // magazine and debit one round instead. VCE weapons handle this explicitly.
            if (__originalMethod.DeclaringType == typeof(RangedWeapon))
            {
                var remove = AccessTools.Method(typeof(Item), nameof(Item.RemoveContained));
                matcher.MatchStartForward(new CodeMatch(op => op.Calls(remove)))
                    .ThrowIfInvalid("Could not locate the RangedWeapon.Use projectile removal.")
                    .Set(OpCodes.Call, AccessTools.Method(typeof(RangedWeaponPatch), nameof(FinishShot)));
            }

            return matcher.InstructionEnumeration();
        }
    }
}

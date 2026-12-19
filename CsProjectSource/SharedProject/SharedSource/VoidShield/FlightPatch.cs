using Barotrauma.Items.Components;
using FarseerPhysics;
using FarseerPhysics.Dynamics;
using FarseerPhysics.Dynamics.Contacts;
using VCE_APS;

namespace VCE_VoidShield;

[HarmonyPatch]
internal static class FlightPatch
{
    private readonly record struct Sweep(Vector2 Start, VoidShield? Blocker = null, int PriorHits = 0);
    private static readonly Dictionary<ItemComponent, Sweep> Sweeps = [];

    [HarmonyPatch(typeof(World), nameof(World.Step), new[] { typeof(float), typeof(SolverIterations) },
        new[] { ArgumentType.Normal, ArgumentType.Ref }), HarmonyPrefix]
    private static void BeforeStep(World __instance)
    {
        if (__instance != GameMain.World) { return; }
        Sweeps.Clear();
        if (VoidShield.AnyActive)
        {
            ActiveProtectionSystem.VisitAirborne(static component =>
                Sweeps[component] = new Sweep(component.Item.WorldPosition));
        }
    }

    // A long body may touch a target beyond the shield while its centre is still in front.
    // Only consider contacts accepted by vanilla. Never run status effects inside locked physics.
    [HarmonyPatch(typeof(Projectile), nameof(Projectile.OnProjectileCollision)), HarmonyPrefix]
    private static void BeforeContact(Projectile __instance, out int __state)
        => __state = __instance.impactQueue.Count;

    [HarmonyPatch(typeof(Projectile), nameof(Projectile.OnProjectileCollision)), HarmonyPostfix]
    private static void ProjectileContact(Projectile __instance, Contact contact, int __state, ref bool __result)
    {
        if (__instance.impactQueue.Count > __state && Blocked(__instance, contact, __state)) { __result = false; }
    }

    [HarmonyPatch(typeof(Throwable), nameof(Throwable.OnCollision)), HarmonyPostfix]
    private static void ThrowableContact(Throwable __instance, Contact contact, ref bool __result)
    {
        if (__result && Blocked(__instance, contact, 0)) { __result = false; }
    }

    private static bool Blocked(ItemComponent component, Contact contact, int priorHits)
    {
        if (!Sweeps.TryGetValue(component, out var sweep)) { return false; }
        if (sweep.Blocker != null) { return true; }
        if (contact.Manifold.PointCount == 0) { return false; }
        contact.GetWorldManifold(out _, out var points);
        var end = ConvertUnits.ToDisplayUnits(points[0]) + (component.Item.Submarine?.Position ?? Vector2.Zero);
        if (VoidShield.FindFirst(sweep.Start, end) is not { } shield) { return false; }
        Sweeps[component] = new Sweep(sweep.Start, shield, priorHits);
        return true;
    }

    [HarmonyPatch(typeof(World), nameof(World.Step), new[] { typeof(float), typeof(SolverIterations) },
        new[] { ArgumentType.Normal, ArgumentType.Ref }), HarmonyPostfix]
    private static void AfterStep(World __instance)
    {
        if (__instance != GameMain.World || Sweeps.Count == 0) { return; }
        foreach (var (component, sweep) in Sweeps)
        {
            var item = component.Item;
            if (item.Removed || item.IsInRemoveQueue || item.IsContained) { continue; }
            // Sweeping the actual displacement catches tunnelling without predicting through walls.
            var shield = sweep.Blocker ?? VoidShield.FindFirst(sweep.Start, item.WorldPosition);
            if (shield == null) { continue; }

            var projectile = component as Projectile;
            if (projectile != null)
            {
                // Preserve piercing contacts before the shield, discard the shielded ones.
                int prior = sweep.Blocker == null ? projectile.impactQueue.Count : sweep.PriorHits;
                while (prior-- > 0 && projectile.impactQueue.TryDequeue(out var hit))
                {
                    projectile.HandleProjectileCollision(hit.Fixture, hit.Normal, hit.LinearVelocity);
                }
                projectile.impactQueue.Clear();
                if (item.Removed || item.IsInRemoveQueue || projectile.removePending || projectile.IsStuckToTarget) { continue; }
            }

            var user = projectile?.User ?? (component as Throwable)?.CurrentThrower;
            ActiveProtectionSystem.Untrack(item);
            item.impactQueue?.Clear();
            item.body.ResetDynamics();
            if (GameMain.NetworkMember is { IsClient: true })
            {
                // Vanilla's temporary hide recovers if the server rejects client prediction.
                projectile?.HideItem();
            }
            else
            {
                item.body.Enabled = false;
                if (Entity.Spawner is { } spawner) { spawner.AddItemToRemoveQueue(item); }
                else { item.Remove(); }
            }
            shield.Intercept(user);
        }
        Sweeps.Clear();
    }
}

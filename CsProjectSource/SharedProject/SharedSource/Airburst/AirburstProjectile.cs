using Barotrauma.Items.Components;
using FarseerPhysics;

namespace VCE_Airburst;

public sealed class AirburstProjectile : Projectile
{
    private enum FuseMode { Arc, Chord, Time }
    private readonly FuseMode mode;
    private readonly float maxLifetime;
    private readonly bool detonateOnImpact;
    private readonly ActionType targetStatusEffectType;
    private Vector2 origin, previous, velocity, gravity;
    private float damping, travelled, age;
    private (float Range, float Time)? programmedFuse;
    private bool flying, awaitingAim;
    private Character? shooter;

    public AirburstProjectile(Item item, ContentXElement element) : base(item, element)
    {
        var config = element.GetChildElement("airburst") ?? element;
        mode = config.GetAttributeEnum("fusemode", FuseMode.Time);
        maxLifetime = config.GetAttributeFloat("maxlifetime", 0);
        detonateOnImpact = config.GetAttributeBool("detonateonimpact", true);
        targetStatusEffectType = config.GetAttributeEnum("targetstatuseffecttype", ActionType.OnAbility);
        if (Hitscan || HitScanCount != 1)
            DebugConsole.AddWarning("AirburstProjectile requires one physical projectile per item: " + item.Name);
        Hitscan = false;
        HitScanCount = 1;
    }

    private Vector2 WorldSim => item.SimPosition + (item.Submarine?.SimPosition ?? Vector2.Zero);

    public override void DoLaunch(Vector2 impulse)
    {
        base.DoLaunch(impulse);
        // Vanilla launch overrides the water drag already loaded from <Body>.
        item.ResetWaterDragCoefficient();
        var body = item.body.FarseerBody;
        origin = previous = WorldSim;
        shooter = User;
        age = travelled = 0;
        velocity = body.LinearVelocity;
        gravity = body.IgnoreGravity ? Vector2.Zero : GameMain.World.Gravity * body.GravityScale;
        damping = body.LinearDamping;
        flying = true;
        awaitingAim = false;
        programmedFuse = null;
#if CLIENT
        if (shooter != null && shooter == Character.Controlled)
        {
            float aim = Vector2.Distance(ConvertUnits.ToSimUnits(shooter.CursorWorldPosition), origin);
            if (float.IsFinite(aim) && aim > 0)
            {
                if (GameMain.Client != null) AirburstNetwork.Send(item.ID, shooter.ID, aim);
                else ProgramFuse(aim);
            }
        }
#else
        if (shooter != null && GameMain.Server?.ConnectedClients.Any(c => c.Character == shooter) == true)
        {
            awaitingAim = true;
            if (AirburstNetwork.Take(item.ID, shooter.ID, out float aim)) Accept(shooter, aim);
        }
#endif
    }

#if SERVER
    internal bool Accept(Character owner, float aim)
    {
        if (!flying || !awaitingAim || shooter != owner) return false;
        awaitingAim = false;
        ProgramFuse(aim);
        return true;
    }
#endif

    private void ProgramFuse(float range)
    {
        float time = mode == FuseMode.Time
            ? AirburstBallistics.TimeAtRange(velocity, gravity, damping, range)
            : float.PositiveInfinity;
        programmedFuse = (range, time);
    }

    public override void Update(float deltaTime, Camera cam)
    {
        if (!flying || GameMain.NetworkMember is { IsClient: true }) { base.Update(deltaTime, cam); return; }
        // An accepted physical hit already has a pending vanilla impact. Let it win this frame.
        if (impactQueue.Count > 0 && (detonateOnImpact || RemoveOnHit)) flying = false;
        base.Update(deltaTime, cam);
        if (!flying || removePending || item.Removed || item.ParentInventory != null || IsStuckToTarget)
        {
            flying = false;
            return;
        }

        Vector2 current = WorldSim;
        float segment = Vector2.Distance(previous, current);
        float before = mode == FuseMode.Chord ? Vector2.Distance(origin, previous) : travelled;
        travelled += segment;
        float after = mode == FuseMode.Chord ? Vector2.Distance(origin, current) : travelled;
        age += deltaTime;
        bool timeMode = mode == FuseMode.Time;
        if (programmedFuse is { } fuse && (timeMode ? age >= fuse.Time : after >= fuse.Range))
        {
            float fraction = timeMode ? (deltaTime > 0 ? 1 - (age - fuse.Time) / deltaTime : 1) :
                after > before ? (fuse.Range - before) / (after - before) : 1;
            Vector2 point = Vector2.Lerp(previous, current, Math.Clamp(fraction, 0, 1));
            item.SetTransform(point - (item.Submarine?.SimPosition ?? Vector2.Zero), item.body.Rotation);
            Burst();
            return;
        }
        if (maxLifetime > 0 && age >= maxLifetime) { Burst(); return; }
        previous = current;
        if (programmedFuse.HasValue || maxLifetime > 0) IsActive = true;
        // An unprogrammed shot should not extend the projectile's vanilla activity.
        else if (!awaitingAim || !IsActive) flying = false;
    }

    private void Burst()
    {
        flying = false;
        Vector2 worldPosition = item.WorldPosition;
        item.body.Enabled = false;
#if SERVER
        // A fuse burst bypasses Projectile's hit handling, which normally sends this event.
        GameMain.Server?.CreateEntityEvent(item, new Item.ApplyStatusEffectEventData(targetStatusEffectType, this, worldPosition: worldPosition));
#endif
        ApplyStatusEffects(targetStatusEffectType, 1, user: shooter, worldPosition: worldPosition);
        if (item.Removed || item.IsInRemoveQueue) { return; }
        if (Entity.Spawner is { Removed: false } spawner) { spawner.AddItemToRemoveQueue(item); }
        else { item.Remove(); }
    }
}

using Barotrauma.Items.Components;

namespace VCE_Smoke;

/// <summary>Attach to a temporary, bodyless item spawned by the authority.</summary>
public sealed partial class SmokeScreen : ItemComponent
{
    private static readonly List<SmokeScreen> clouds = [];
    internal static bool Any => clouds.Count != 0;
    private float elapsed;
    private bool registered;

    [Serialize(250f, IsPropertySaveable.No)] public float Radius { get; set; }
    [Serialize(0f, IsPropertySaveable.No)] public float InitialRadius { get; set; }
    [Serialize(15f, IsPropertySaveable.No)] public float Duration { get; set; }
    [Serialize(1f, IsPropertySaveable.No)] public float ExpansionTime { get; set; }
    [Serialize(2f, IsPropertySaveable.No)] public float DissipationTime { get; set; }
    [Serialize(true, IsPropertySaveable.No)] public bool BlockVision { get; set; }
    [Serialize(true, IsPropertySaveable.No)] public bool BlockLight { get; set; }
    [Serialize(true, IsPropertySaveable.No)] public bool BlockAIVisibility { get; set; }
    [Serialize(true, IsPropertySaveable.No)] public bool BlockAITurretVisibility { get; set; }
    [Serialize(true, IsPropertySaveable.No)] public bool BlockAIItemDetection { get; set; }
    [Serialize(0f, IsPropertySaveable.No)] public float InternalVisibilityRange { get; set; }
    [Serialize(true, IsPropertySaveable.No)] public bool PreserveLastKnownPosition { get; set; }
    [Serialize(true, IsPropertySaveable.No)] public bool RemoveOnEnd { get; set; }
    [Serialize(12, IsPropertySaveable.No)] public int SegmentCount { get; set; }

    [Serialize(1f, IsPropertySaveable.No)] public float ParticleScale { get; set; }

    public float CurrentRadius { get; private set; }

    public SmokeScreen(Item item, ContentXElement element) : base(item, element)
    {
        LoadParticles(element);
        UpdateWhenBroken = true;
        IsActive = element.GetAttributeBool("isactive", true);
    }

    public override bool IsActive
    {
        get => base.IsActive;
        set
        {
            if (!value && registered) Stop();
            base.IsActive = value;
        }
    }

    public override void Update(float deltaTime, Camera cam)
    {
        if (!registered)
        {
            // Item.FindHull does not assign a submarine to a bodyless world spawn.
            // Convert the anchor once, before registering either LOS or light edges.
            if (item.body == null && item.ParentInventory == null && item.Submarine == null &&
                item.FindHull()?.Submarine is { } sub)
            {
                item.SetTransform(FarseerPhysics.ConvertUnits.ToSimUnits(item.WorldPosition - sub.Position),
                    0f, findNewHull: false, forceSubmarine: sub);
            }
            if (RemoveOnEnd) item.ShouldBeSaved = false;
            clouds.Add(this);
            registered = true;
        }
        elapsed += deltaTime;
        if (!(elapsed < Duration) || !float.IsFinite(Duration) || !float.IsFinite(Radius) || Radius <= 0)
        {
            IsActive = false;
            if (RemoveOnEnd && GameMain.NetworkMember is not { IsClient: true } && !item.IsInRemoveQueue)
                Entity.Spawner?.AddEntityToRemoveQueue(item);
            return;
        }
        float grow = ExpansionTime > 0 ? elapsed / ExpansionTime : 1;
        float fade = DissipationTime > 0 ? (Duration - elapsed) / DissipationTime : 1;
        float max = Math.Min(Radius, 5000);
        float initial = float.IsFinite(InitialRadius) ? Math.Clamp(InitialRadius, 0, max) : 0;
        CurrentRadius = Math.Min(MathHelper.Lerp(initial, max, Math.Min(1, grow)), max * fade);
        EmitParticles(deltaTime);
        bool barriersChanged = UpdateBarriers();
        UpdateVisuals(deltaTime, barriersChanged);
    }

    partial void LoadParticles(ContentXElement element);
    partial void EmitParticles(float deltaTime);
    partial void StopParticles();
    partial void UpdateVisuals(float dt, bool barriersChanged);
    partial void RemoveVisuals();

    private void Stop()
    {
        clouds.Remove(this);
        registered = false;
        CurrentRadius = elapsed = 0;
        StopParticles();
        RemoveVisuals();
    }

    public override void RemoveComponentSpecific()
    {
        Stop();
        base.RemoveComponentSpecific();
    }

    internal static void EndRound(GameSession session) => Clear();
    internal static void Clear()
    {
        while (clouds.Count > 0) clouds[^1].Stop();
    }

    internal enum Sense { Sight, Turret, ItemSearch }

    internal static SmokeScreen? Blocking(ISpatialEntity observer, ISpatialEntity target, Sense sense = Sense.Sight)
    {
        if (!Any || ReferenceEquals(observer, target)) return null;
        Vector2 eye = observer is Character { AnimController: { SimplePhysicsEnabled: false } } c
            ? c.GetSeeingLimb()?.WorldPosition ?? c.WorldPosition : observer.WorldPosition;
        Vector2 end = target is Limb limb ? limb.character.WorldPosition : target.WorldPosition;
        Vector2 ray = end - eye;
        float length2 = ray.LengthSquared();
        foreach (var cloud in clouds)
        {
            if (cloud.item.Removed || cloud.CurrentRadius <= 0 || !(sense switch
            {
                Sense.Turret => cloud.BlockAITurretVisibility,
                Sense.ItemSearch => cloud.BlockAIItemDetection,
                _ => cloud.BlockAIVisibility
            })) continue;
            Vector2 offset = cloud.item.WorldPosition - eye;
            float r2 = cloud.CurrentRadius * cloud.CurrentRadius;
            if (cloud.InternalVisibilityRange > 0 && length2 <= MathUtils.Pow2(cloud.InternalVisibilityRange)
                && offset.LengthSquared() <= r2 && (offset - ray).LengthSquared() <= r2) continue;
            if (cloud.IntersectsSmoke(-offset, ray, length2)) return cloud;
        }
        return null;
    }
}

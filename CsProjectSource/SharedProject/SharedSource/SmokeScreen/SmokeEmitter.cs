using Barotrauma.Items.Components;
using FarseerPhysics;

namespace VCE_Smoke;

/// <summary>Arm via Use on release. Only the authority creates the independent cloud items.</summary>
public sealed class SmokeEmitter : ItemComponent
{
    [Serialize("", IsPropertySaveable.No)] public Identifier CloudIdentifier { get; set; }
    [Serialize(72f, IsPropertySaveable.No)] public float EmissionDistance { get; set; }
    [Serialize(3f, IsPropertySaveable.No)] public float EmissionDuration { get; set; }
    [Serialize(24, IsPropertySaveable.No)] public int MaxClouds { get; set; }

    private ItemPrefab? prefab;
    private Submarine? frame;
    private Vector2 previous;
    private float carry, remaining;
    private int count;

    public SmokeEmitter(Item item, ContentXElement element) : base(item, element)
    {
        IsActive = false;
    }

    public override bool Use(float deltaTime, Character? character = null)
    {
        if (IsActive || item.ParentInventory != null || GameMain.NetworkMember is { IsClient: true } ||
            !float.IsFinite(EmissionDistance) || EmissionDistance < 1 ||
            !float.IsFinite(EmissionDuration) || EmissionDuration <= 0 ||
            !ItemPrefab.Prefabs.TryGet(CloudIdentifier, out prefab) || prefab == item.Prefab) return false;

        remaining = EmissionDuration;
        count = 0;
        IsActive = true;
        StartSegment();
        return true;
    }

    private void StartSegment()
    {
        carry = 0;
        frame = item.Submarine;
        previous = item.Position;
        Emit(previous);
    }

    private void Emit(Vector2 position)
    {
        if (prefab == null || Entity.Spawner == null || count >= Math.Clamp(MaxClouds, 1, 64)) return;
        Entity.Spawner.AddItemToSpawnQueue(prefab, position, frame);
        count++;
    }

    public override void Update(float deltaTime, Camera cam)
    {
        remaining -= deltaTime;
        if (remaining < 0 || item.ParentInventory != null || prefab == null || item.IsInRemoveQueue ||
            count >= Math.Clamp(MaxClouds, 1, 64) || GameMain.NetworkMember is { IsClient: true })
        {
            IsActive = false;
            return;
        }
        Vector2 now = item.Position;
        Vector2 delta = now - previous;
        float length = delta.Length();
        if (frame != item.Submarine || length > 500 || (length > 0.01f && CrossesBarrier(previous, now, frame)))
        {
            // Never connect coordinate systems, teleports, or a chord cutting through a wall.
            StartSegment();
            return;
        }
        if (length <= 0.01f) return;
        float step = Math.Max(1, EmissionDistance);
        for (float distance = step - carry; distance <= length && count < Math.Clamp(MaxClouds, 1, 64); distance += step)
            Emit(previous + delta * (distance / length));
        carry = (carry + length) % step;
        previous = now;
    }

    private static bool CrossesBarrier(Vector2 from, Vector2 to, Submarine? sub)
    {
        bool blocked = false;
        GameMain.World.RayCast((fixture, _, _, _) =>
        {
            if (!SmokeScreen.IsBarrier(fixture, sub)) return -1;
            blocked = true;
            return 0;
        }, ConvertUnits.ToSimUnits(from), ConvertUnits.ToSimUnits(to));
        return blocked;
    }
}

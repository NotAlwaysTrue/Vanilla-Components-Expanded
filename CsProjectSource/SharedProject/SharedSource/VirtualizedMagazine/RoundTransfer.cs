namespace VCE_VirtualizedMagazine;

// A pending transfer holds references only. Neither side loses inventory before the timer matures.
internal sealed class RoundTransfer
{
    private readonly Item source;
    private readonly VirtualizedMagazine? donor;
    private readonly VirtualizedAmmoStorage? package;
    private readonly Identifier[]? donorBuffer;
    private readonly VirtualizedMagazine destination;
    private readonly Inventory? fromInventory, toInventory;
    private readonly double secondsPerRound;
    private double elapsed;
    private uint fromVersion, toVersion;
    private int remaining;

    private RoundTransfer(Item source, VirtualizedMagazine destination, int amount, double seconds)
    {
        this.source = source;
        this.destination = destination;
        donor = source.GetComponent<VirtualizedMagazine>();
        package = source.GetComponent<VirtualizedAmmoStorage>();
        if (donor != null) { donorBuffer = new Identifier[donor.LoadedCount]; }
        fromInventory = source.ParentInventory;
        toInventory = destination.Item.ParentInventory;
        fromVersion = donor?.RoundsVersion ?? 0;
        toVersion = destination.RoundsVersion;
        remaining = amount;
        secondsPerRound = seconds;
    }

    internal static RoundTransfer? Create(Item source, VirtualizedMagazine destination, int limit, Character? user, double baseSeconds)
    {
        if (source == destination.Item || Gone(source) || Gone(destination.Item)) { return null; }
        int count = Math.Min(limit, destination.MaxSize - destination.LoadedCount);
        if (count <= 0) { return null; }
        if (source.GetComponent<VirtualizedMagazine>() is { } donor)
        {
            count = donor.LoadedAmmoIdentifiers.Where(destination.IsAmmoCompatible).Take(count).Count();
        }
        else if (source.GetComponent<VirtualizedAmmoStorage>() is { } package && destination.IsAmmoCompatible(package.AmmoIdentifier))
        {
            count = Math.Min(count, (int)source.Condition);
        }
        else { return null; }
        if (count <= 0) { return null; }
        float skill = user?.GetSkillLevel(Tags.WeaponsSkill) ?? 0f;
        if (!float.IsFinite(skill) || skill < 0) { skill = 0; }
        // Each 100 points adds one base rate. Zero skill still has a finite, nonzero duration.
        return new RoundTransfer(source, destination, count, baseSeconds / (1d + skill / 100d));
    }

    private static bool Gone(Item item) => item.Removed || item.IsInRemoveQueue;

    internal bool Matches(Item from, Item to) => source == from && destination.Item == to;

    // Returns true while the same pair can continue. A swap or another writer invalidates this job.
    internal bool Advance(float deltaTime)
    {
        if (Gone(source) || Gone(destination.Item) || source.ParentInventory != fromInventory ||
            destination.Item.ParentInventory != toInventory || destination.RoundsVersion != toVersion ||
            (donor != null && donor.RoundsVersion != fromVersion)) { return false; }
        if (!float.IsFinite(deltaTime) || deltaTime <= 0) { return true; }
        elapsed += deltaTime;
        // Preserve fractional progress and batch completed intervals on a long frame.
        int due = (int)Math.Min(remaining, Math.Floor((elapsed + 1e-7) / secondsPerRound));
        if (due == 0) { return true; }
        elapsed -= due * secondsPerRound;
        due = Math.Min(due, destination.MaxSize - destination.LoadedCount);
        if (due <= 0) { return false; }
        if (donor != null)
        {
            // Preserve Combine's bottom-first order, including incompatible entries left in the donor.
            int size = donor.LoadedCount;
            if (donorBuffer == null || size > donorBuffer.Length) { return false; }
            donor.LoadedAmmoIdentifiers.CopyTo(donorBuffer, 0);
            donor.LoadedAmmoIdentifiers.Clear();
            int moved = 0;
            for (int i = size - 1; i >= 0; i--)
            {
                var id = donorBuffer[i];
                if (moved < due && destination.IsAmmoCompatible(id))
                {
                    destination.LoadedAmmoIdentifiers.Push(id);
                    moved++;
                }
                else { donor.LoadedAmmoIdentifiers.Push(id); }
            }
            if (moved == 0) { return false; }
            remaining -= moved;
            donor.UpdateAmmoData();
            fromVersion = donor.RoundsVersion;
        }
        else
        {
            if (package == null || !destination.IsAmmoCompatible(package.AmmoIdentifier)) { return false; }
            due = Math.Min(due, (int)source.Condition);
            if (due <= 0) { return false; }
            float before = source.Condition;
            source.Condition = before - due;
            if (source.Condition != before - due) { source.Condition = before; return false; }
            for (int i = 0; i < due; i++) { destination.LoadedAmmoIdentifiers.Push(package.AmmoIdentifier); }
            remaining -= due;
        }
        destination.UpdateAmmoData();
        toVersion = destination.RoundsVersion;
        return remaining > 0 && destination.LoadedCount < destination.MaxSize;
    }
}

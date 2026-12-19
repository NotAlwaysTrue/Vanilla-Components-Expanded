using Barotrauma.Items.Components;

namespace VCE_VirtualizedMagazine;

public class VirtualizedMagazineLoader : ItemComponent
{
    [Serialize(1, IsPropertySaveable.Yes)]
    public int PushAmount { get; set; }

    /// <summary>Fixed seconds per operation, independent of batch size and Weapons skill.</summary>
    public float LoadTime { get; }

    private RoundTransfer? transfer;
    private Inventory? holder;
    private bool checkSlots, activatedForTransfer;

    public VirtualizedMagazineLoader(Item item, ContentXElement element) : base(item, element)
    {
        PushAmount = element.GetAttributeInt("DefaultLoadAmount", 1);
        LoadTime = RoundTransfer.ReadSeconds(element, nameof(LoadTime), 0.5f);
    }

    public override bool Use(float deltaTime, Character? character = null)
    {
        if (Item.OwnInventory is not { Capacity: >= 2 } inventory ||
            inventory.GetItemAt(0)?.GetComponent<VirtualizedAmmoStorage>() is not { } storage ||
            inventory.GetItemAt(1)?.GetComponent<VirtualizedMagazine>() is not { } magazine) { return false; }
        return Start(storage, magazine, requireSlots: true);
    }

    public void LoadStatic(VirtualizedAmmoStorage storage, VirtualizedMagazine magazine) =>
        Start(storage, magazine, requireSlots: false);

    private bool Start(VirtualizedAmmoStorage storage, VirtualizedMagazine magazine, bool requireSlots)
    {
        if (GameMain.NetworkMember is { IsClient: true } || transfer != null || Item.Condition <= 0) { return false; }
        var next = RoundTransfer.CreateBatch(storage, magazine, PushAmount, LoadTime);
        if (next == null) { return false; }
        holder = Item.ParentInventory;
        activatedForTransfer = !IsActive;
        IsActive = true;
        checkSlots = requireSlots;
        transfer = next;
        return true;
    }

    public override void Update(float deltaTime, Camera cam)
    {
        if (!activatedForTransfer) { base.Update(deltaTime, cam); }
        if (transfer == null) { return; }
        if (Item.ParentInventory != holder || Item.Removed || Item.IsInRemoveQueue || Item.Condition <= 0 ||
            (checkSlots && (Item.OwnInventory is not { Capacity: >= 2 } inventory ||
                inventory.GetItemAt(0) is not { } from || inventory.GetItemAt(1) is not { } to || !transfer.Matches(from, to))) ||
            !transfer.Advance(deltaTime))
        {
            StopTransfer();
        }
    }

    public override void UpdateBroken(float deltaTime, Camera cam)
    {
        base.UpdateBroken(deltaTime, cam);
        StopTransfer();
    }

    private void StopTransfer()
    {
        transfer = null;
        holder = null;
        if (activatedForTransfer) { IsActive = false; }
        activatedForTransfer = false;
    }
}

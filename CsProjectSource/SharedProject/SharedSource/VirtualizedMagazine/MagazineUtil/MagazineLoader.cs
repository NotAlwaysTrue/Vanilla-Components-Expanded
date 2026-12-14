using Barotrauma.Items.Components;

namespace VCE_VirtualizedMagazine;

public class VirtualizedMagazineLoader : ItemComponent
{
    [Serialize(1, IsPropertySaveable.Yes)]
    public int PushAmount { get; set; }

    private RoundTransfer? transfer;
    private Inventory? holder;
    private bool checkSlots, activatedForTransfer;

    public VirtualizedMagazineLoader(Item item, ContentXElement element) : base(item, element)
    {
        PushAmount = element.GetAttributeInt("DefaultLoadAmount", 1);
    }

    public override bool Use(float deltaTime, Character? character = null)
    {
        if (Item.OwnInventory is not { Capacity: >= 2 } inventory ||
            inventory.GetItemAt(0)?.GetComponent<VirtualizedAmmoStorage>() is not { } storage ||
            inventory.GetItemAt(1)?.GetComponent<VirtualizedMagazine>() is not { } magazine) { return false; }
        return Start(storage, magazine, character, requireSlots: true);
    }

    public void LoadStatic(VirtualizedAmmoStorage storage, VirtualizedMagazine magazine) =>
        Start(storage, magazine, null, requireSlots: false);

    private bool Start(VirtualizedAmmoStorage storage, VirtualizedMagazine magazine, Character? character, bool requireSlots)
    {
        if (GameMain.NetworkMember is { IsClient: true } || transfer != null || Item.Condition <= 0) { return false; }
        var next = RoundTransfer.Create(storage.Item, magazine, PushAmount, character, baseSeconds: 0.5);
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

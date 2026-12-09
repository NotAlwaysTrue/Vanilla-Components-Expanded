using Barotrauma.Networking;

namespace VCE_VirtualizedMagazine;

public partial class VirtualizedMagazine
{
    private interface IAmmoEvent : IEventData { }
    private sealed record SnapshotPage(uint Revision, int Total, int Offset, Identifier[] Rounds) : IAmmoEvent;

    // Barotrauma coalesces equal unsent events and retains unique events for mid-round joins.
    // Reuse this event until the next full snapshot; every write describes the whole run so far.
    private sealed class PopRun(uint baseRevision, int count) : IAmmoEvent
    {
        public readonly uint BaseRevision = baseRevision;
        public uint Revision = baseRevision;
        public int Remaining = count;
    }

    private Identifier[]? syncedAmmo;
    private PopRun popRun = new(0, 0);
    private int? pendingPops = 0; // null means a change other than a known top pop needs comparison.
    private double nextStateRequest;

    private SnapshotPage Page(int offset) => new(popRun.Revision, popRun.Remaining, offset, syncedAmmo ?? []);
    public override IEventData ServerGetEventData()
    {
        if (syncedAmmo == null)
        {
            syncedAmmo = LoadedAmmoIdentifiersArray;
            popRun = new PopRun(0, syncedAmmo.Length);
        }
        return Page(0);
    }
    public override bool ValidateEventData(NetEntityEvent.IData data) => TryExtractEventData<IAmmoEvent>(data, out _);

    partial void SyncAmmoState(bool topPop)
    {
        if (GameMain.Server == null) { return; }
        pendingPops = topPop ? pendingPops + 1 : null;
        // Restored inventories enqueue the item spawn after loading its components.
        IsActive = true;
    }

    private void FlushPendingAmmoState()
    {
        if (pendingPops == 0) { return; }
        int? popped = pendingPops;
        pendingPops = 0;
        if (syncedAmmo != null && popped == popRun.Remaining - LoadedCount)
        {
            popRun.Remaining = LoadedCount;
            popRun.Revision++;
            Item.CreateServerEvent(this, popRun);
            return;
        }

        var rounds = LoadedAmmoIdentifiersArray;
        if (syncedAmmo != null && syncedAmmo.AsSpan(0, popRun.Remaining).SequenceEqual(rounds)) { return; }
        syncedAmmo = rounds;
        popRun = new PopRun(unchecked(popRun.Revision + 1), rounds.Length);
        SendAmmoState();
    }

    private void SendAmmoState()
    {
        Item.CreateServerEvent(this, ServerGetEventData());
        for (int start = RoundsPerPage; start < popRun.Remaining; start += RoundsPerPage)
        {
            Item.CreateServerEvent(this, Page(start));
        }
    }

    public void ServerEventWrite(IWriteMessage msg, Client client, NetEntityEvent.IData extraData = null!)
    {
        var state = ExtractEventData<IAmmoEvent>(extraData);
        if (state is PopRun run)
        {
            msg.WriteUInt32(run.Revision);
            msg.WriteInt32(~run.Remaining);
            msg.WriteUInt32(run.BaseRevision);
            return;
        }

        var page = (SnapshotPage)state;
        msg.WriteUInt32(page.Revision);
        msg.WriteInt32(page.Total);
        msg.WriteInt32(page.Offset);
        int end = Math.Min(page.Offset + RoundsPerPage, page.Total);
        for (int i = page.Offset; i < end; i++)
        {
            msg.WriteUInt32(ItemPrefab.Prefabs.TryGet(page.Rounds[i], out var prefab) ? prefab.UintIdentifier : 0);
        }
    }

    public void ServerEventRead(IReadMessage msg, Client client)
    {
        msg.ReadUInt32();
        if (Timing.TotalTime < nextStateRequest) { return; }
        nextStateRequest = Timing.TotalTime + 0.5;
        SendAmmoState();
    }
}

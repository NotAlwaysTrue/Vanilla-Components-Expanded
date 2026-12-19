using Barotrauma.Networking;

namespace VCE_VirtualizedMagazine;

public partial class VirtualizedMagazine
{
    private const int MaxNetworkRounds = 1000000;
    private sealed record AmmoRequest(uint Revision) : IEventData;
    private readonly record struct PopDelta(uint Revision, uint BaseRevision, int Remaining);
    private sealed class IncomingSnapshot(uint revision, int total)
    {
        public readonly uint Revision = revision;
        public readonly Identifier[] Rounds = new Identifier[total];
        public readonly bool[] Pages = new bool[Math.Max(1, (total + RoundsPerPage - 1) / RoundsPerPage)];
        public readonly Dictionary<uint, Identifier> Identifiers = new();
        public int PagesReceived;
    }

    private uint ammoRevision;
    private Identifier[]? confirmedRounds;
    private int confirmedCount;
    private bool localStackDirty;
    private double? reconcileAt;
    private IncomingSnapshot? incoming;
    private PopDelta? pendingDelta;
    private double? nextAmmoRequest;
    private (ushort SourceId, double ExpiresAt)? pendingTransferRequest;

    public override bool ValidateEventData(NetEntityEvent.IData data) => TryExtractEventData<AmmoRequest>(data, out _);

    public void ClientEventWrite(IWriteMessage msg, NetEntityEvent.IData extraData = null!)
        => msg.WriteUInt32(ExtractEventData<AmmoRequest>(extraData).Revision);

    private static bool Newer(uint a, uint b) => unchecked((int)(a - b)) > 0;

    partial void SyncAmmoState(bool topPop)
    {
        pendingTransferRequest = null;
        if (!topPop) { localStackDirty = true; }
        if (confirmedRounds == null) { return; }
        IsActive = true;
        reconcileAt = Timing.TotalTime + 1;
    }

    public void ClientEventRead(IReadMessage msg, float sendingTime)
    {
        uint revision = msg.ReadUInt32();
        int total = msg.ReadInt32();
        if (total < 0)
        {
            uint baseRevision = msg.ReadUInt32();
            if (~total > MaxNetworkRounds || !Newer(revision, baseRevision) ||
                (confirmedRounds != null && !Newer(revision, ammoRevision))) { return; }
            if (pendingDelta == null || Newer(revision, pendingDelta.Value.Revision))
            {
                pendingDelta = new PopDelta(revision, baseRevision, ~total);
            }
        }
        else
        {
            ReadSnapshotPage(msg, revision, total);
        }

        if (pendingDelta is { } delta && confirmedRounds != null)
        {
            if (!Newer(delta.Revision, ammoRevision)) { pendingDelta = null; }
            else if (!Newer(delta.BaseRevision, ammoRevision) && delta.Remaining < confirmedCount)
            {
                SetConfirmedCount(delta.Revision, delta.Remaining);
                pendingDelta = null;
                if (incoming != null && !Newer(incoming.Revision, ammoRevision)) { incoming = null; }
            }
        }

        if (incoming == null && pendingDelta == null) { nextAmmoRequest = null; }
        else
        {
            IsActive = true;
            nextAmmoRequest ??= Timing.TotalTime + 0.5;
        }
    }

    private void ReadSnapshotPage(IReadMessage msg, uint revision, int total)
    {
        int offset = msg.ReadInt32();
        if (offset < 0 || offset > total) { return; }
        int count = Math.Min(RoundsPerPage, total - offset);
        int page = offset / RoundsPerPage;
        bool obsolete = confirmedRounds != null && !Newer(revision, ammoRevision);
        if (obsolete || total > MaxNetworkRounds || offset % RoundsPerPage != 0 || (offset != 0 && offset == total) ||
            (incoming != null && Newer(incoming.Revision, revision)))
        {
            // Entity events share a bit stream; an ignored page still occupies its payload.
            msg.BitPosition += count * 32;
            return;
        }

        if (incoming == null || incoming.Revision != revision) { incoming = new IncomingSnapshot(revision, total); }
        if (incoming.Rounds.Length != total || incoming.Pages[page] || total > MaxSize)
        {
            msg.BitPosition += count * 32;
            return;
        }
        for (int i = offset; i < offset + count; i++)
        {
            uint prefabId = msg.ReadUInt32();
            if (!incoming.Identifiers.TryGetValue(prefabId, out var id))
            {
                var prefab = ItemPrefab.Prefabs.Find(p => p.UintIdentifier == prefabId);
                if (prefab == null || !IsAmmoCompatible(prefab.Identifier))
                {
                    msg.BitPosition += (offset + count - i - 1) * 32;
                    return;
                }
                id = prefab.Identifier;
                incoming.Identifiers.Add(prefabId, id);
            }
            incoming.Rounds[i] = id;
        }
        incoming.Pages[page] = true;
        if (++incoming.PagesReceived != incoming.Pages.Length)
        {
            nextAmmoRequest = Math.Max(nextAmmoRequest ?? 0, Timing.TotalTime + 0.5);
            return;
        }
        confirmedRounds = incoming.Rounds;
        incoming = null;
        localStackDirty = true;
        SetConfirmedCount(revision, total);
    }

    private void SetConfirmedCount(uint revision, int count)
    {
        ammoRevision = revision;
        confirmedCount = count;
        // Vanilla may skip a one-point condition change. A transfer can stop on exactly
        // that round, so apply the confirmed count even if local prediction got it right.
        if (Item.Condition != count)
        {
            Item.SetCondition(count, isNetworkEvent: true, executeEffects: false);
        }
        if (localStackDirty || LoadedCount != count)
        {
            // Local firing can already have popped past this confirmation. Restore just the missing suffix.
            if (localStackDirty) { LoadedAmmoIdentifiers.Clear(); }
            while (LoadedCount > count) { LoadedAmmoIdentifiers.Pop(); }
            while (LoadedCount < count) { LoadedAmmoIdentifiers.Push(confirmedRounds![LoadedCount]); }
            UpdateAmmoData(Inventory.FindItemByIdentifier(virtprojID));
            localStackDirty = false;
        }
        reconcileAt = null;
    }

    private void UpdateAmmoSync()
    {
        // A rejected prediction (or a late local shot echo) can be the last change we see.
        if (reconcileAt is { } deadline && Timing.TotalTime >= deadline)
        {
            SetConfirmedCount(ammoRevision, confirmedCount);
        }
        if (nextAmmoRequest is not { } time || Timing.TotalTime < time) { return; }
        nextAmmoRequest = Timing.TotalTime + 1;
        Item.CreateClientEvent(this, new AmmoRequest(ammoRevision));
    }
}

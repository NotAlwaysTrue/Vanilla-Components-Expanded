using Barotrauma.Networking;

namespace VCE_VirtualizedMagazine;

public sealed partial class AmmoLoader
{
    private uint receivingRevision;
    private string?[] pages = [];
    private int remainingPages;
    private bool hasSnapshot;
    private float refreshTimer;

    // Was "pages.All(p => p != null)", which scanned every page (usually dozens for a large stock) on every frame:
    // UpdateClientState, UpdateHUDComponentSpecific and each stock tile query IsSynchronized.
    public bool IsSynchronized => GameMain.Client == null || (hasSnapshot && receivingRevision == revision);

    public void UpdateClientState(float deltaTime)
    {
        refreshTimer -= deltaTime;
        if (GameMain.Client != null && refreshTimer <= 0 && !IsSynchronized)
        {
            refreshTimer = 2;
            Send(Command.Refresh);
        }
    }

    public void RequestLoad(AmmoRun[] plan) => RequestTemplate([], plan, [], false, false);

    public void RequestTemplate(AmmoRun[] start, AmmoRun[] main, AmmoRun[] end, bool repeat, bool all)
    {
        if (!IsSynchronized || (!all && Target == null) || !AmmoPlan.ValidSections(start, main, end)) { return; }
        Send(all ? Command.LoadAll : Command.Load, main, index: repeat ? 1 : 0, start: start, end: end);
    }

    public void RequestUnload() => Send(Command.Unload);

    public void RequestSelectSlot(int index)
    {
        if (TargetSlotCount <= 0) { return; }
        targetSlot = Math.Clamp(index, 0, TargetSlotCount - 1);
        message = "";
        uiDirty = true;
    }

    private void ShowResult(RackResult result, bool stale)
    {
        message = stale ? L("stale").Value : result.Completed + result.Skipped == 0 ? L("nomagazine").Value :
            $"{L("completed")} {result.Completed} · {result.Rounds} {L("rounds")} · {L("skipped")} {result.Skipped}" +
            (result.Retained == 0 ? "" : $" · {L("retained")} {result.Retained}");
        uiDirty = true;
    }

    public void RequestWithdraw(string id)
    {
        if (IsSynchronized && IsProjectile(id)) { Send(Command.Withdraw, [new(id, 1)]); }
    }

    public void RequestSavePreset(string name, AmmoRun[] start, AmmoRun[] main, AmmoRun[] end, bool repeat = false)
    {
        if (!IsSynchronized) { return; }
        if (AmmoPlan.ValidSections(start, main, end)) { Send(Command.SavePreset, main, name, repeat ? 1 : 0, start, end); }
    }
    public void RequestDeletePreset(string name) => Send(Command.DeletePreset, null, name);
    public void RequestMovePreset(string name, int index) => Send(Command.MovePreset, null, name, index);

    public override bool ValidateEventData(NetEntityEvent.IData data) => TryExtractEventData<Request>(data, out _);

    private void Send(Command command, AmmoRun[]? plan = null, string name = "", int index = 0,
        AmmoRun[]? start = null, AmmoRun[]? end = null)
    {
        var request = new Request(command, revision, Target?.Item.ID ?? 0, plan ?? [], name, index, start, end);
        if (GameMain.Client != null)
        {
            Item.CreateClientEvent(this, request);
        }
        else if (command is Command.Load or Command.LoadAll or Command.Unload or Command.UnloadAll)
        {
            ShowResult(ApplyRackRequest(request), false);
        }
        else if (command == Command.Withdraw && plan is { Length: 1 }) { TryWithdraw(plan[0].Id); }
        else { ApplyPresetCommand(command, plan ?? [], name, index, start, end); }
    }

    public void ClientEventWrite(IWriteMessage msg, NetEntityEvent.IData extraData = null!)
    {
        var request = ExtractEventData<Request>(extraData);
        WriteRequest(msg, request);
    }

    public void ClientEventRead(IReadMessage msg, float sendingTime)
    {
        // Kind 1 is the arrangement (preset) list; it arrives only when presets change.
        byte kind = msg.ReadByte();
        if (kind == 1) { ReadPresetList(msg); return; }
        if (kind == 2)
        {
            ShowResult(new(msg.ReadInt32(), msg.ReadInt32(), msg.ReadInt32(), msg.ReadInt32()), msg.ReadBoolean());
            return;
        }
        if (kind != 0) { return; }
        uint incomingRevision = msg.ReadUInt32();
        int index = msg.ReadInt32();
        int count = msg.ReadInt32();
        string data = msg.ReadString();
        if (count is < 1 or > MaxSnapshotPages || index < 0 || index >= count || data.Length > SnapshotPageSize) { return; }
        if (hasSnapshot && incomingRevision <= revision) { return; }
        if (incomingRevision < receivingRevision) { return; }
        if (pages.Length == 0 || receivingRevision != incomingRevision)
        {
            receivingRevision = incomingRevision;
            pages = new string?[count];
            remainingPages = count;
        }
        if (pages.Length != count) { return; }
        if (pages[index] == null) { remainingPages--; }
        pages[index] = data;
        if (remainingPages != 0) { return; }
        var snapshot = DecodeSnapshot(string.Concat(pages));
        // Free the pages once decoded: a large stock keeps hundreds of strings alive otherwise.
        pages = [];
        if (snapshot?.Stock == null || snapshot.Revision != incomingRevision) { return; }
        var restored = new AmmoStock();
        if (snapshot.Stock.Count != 0 && !restored.TryAdd(snapshot.Stock)) { return; }
        var receivedSupplies = snapshot.Supplies ?? [];
        if (!ValidSupplies(receivedSupplies) || (snapshot.SupplyError && receivedSupplies.Length != 0)) { return; }
        SetSupplies(receivedSupplies.Select(p => p with
        {
            Costs = new Dictionary<string, double>(p.Costs, StringComparer.OrdinalIgnoreCase)
        }).ToArray());
        supplyError = snapshot.SupplyError;
        Stock = restored;
        revision = snapshot.Revision;
        hasSnapshot = true;
        uiDirty = true;
    }

    /// <summary>The arrangement list is synced only when the server saves a preset, never with stock updates.</summary>
    private void ReadPresetList(IReadMessage msg)
    {
        msg.ReadUInt32();
        int count = msg.ReadUInt16();
        if (count > AmmoPlan.MaxGroups * 4) { return; }
        var presets = new List<(string Name, AmmoRun[] Start, AmmoRun[] Main, AmmoRun[] End, bool AutoRepeat)>(count);
        for (int i = 0; i < count; i++)
        {
            string name = msg.ReadString();
            AmmoRun[] ReadSection()
            {
                int runs = msg.ReadByte();
                var section = new AmmoRun[runs];
                for (int j = 0; j < runs; j++) { section[j] = new AmmoRun(msg.ReadString(), msg.ReadUInt16()); }
                return section;
            }
            var start = ReadSection();
            var main = ReadSection();
            var end = ReadSection();
            AmmoRun[] all = [.. start, .. main, .. end];
            if (name.Length is 0 or > MagazinePresetLibrary.MaxNameLength || !AmmoPlan.IsValid(all, AmmoPlan.MaxRounds)) { return; }
            presets.Add((name, start, main, end, msg.ReadBoolean()));
        }
        // The server owns the preset files, so its list replaces whatever this client had cached.
        MagazinePresetLibrary.ApplyRemote(presets);
        uiDirty = true;
    }
}

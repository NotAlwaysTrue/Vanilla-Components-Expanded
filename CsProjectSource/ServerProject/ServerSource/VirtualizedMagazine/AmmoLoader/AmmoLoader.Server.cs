using Barotrauma.Networking;

namespace VCE_VirtualizedMagazine;

public sealed partial class AmmoLoader
{
    private double nextRefresh;
    // Encoded snapshot pages are cached per (revision, stock version): re-serialising a large stock for every queued
    // page event is what made the machine slow once a player stored hundreds of ammo types.
    private string[] pages = [];
    private uint capturedRevision, capturedStockVersion;
    private sealed record ReportEvent(byte Owner, RackResult Result, bool Stale, uint Revision) : IEventData;
    private sealed record SnapshotPage(int Index) : IEventData;

    public override IEventData ServerGetEventData() => new SnapshotPage(0);
    /// <summary>
    /// <c>Item.CreateServerEvent</c> runs this before queueing and throws when it returns false, so every kind this
    /// component publishes has to be accepted here: the stock snapshot pages and the preset (arrangement) list.
    /// </summary>
    public override bool ValidateEventData(NetEntityEvent.IData data) =>
        TryExtractEventData<SnapshotPage>(data, out _) || TryExtractEventData<PresetListSnapshot>(data, out _) ||
        TryExtractEventData<ReportEvent>(data, out _);

    partial void PublishState()
    {
        if (GameMain.Server == null) { return; }
        // Only the page index travels in the event; the payload is written from the current capture in ServerEventWrite.
        // Stable indices let the game's mid-round sync retain one event per page instead of every revision.
        int count = CapturePages().Length;
        for (int i = 0; i < count; i++) { Item.CreateServerEvent(this, new SnapshotPage(i)); }
    }

    private string[] CapturePages()
    {
        if (pages.Length > 0 && capturedRevision == revision && capturedStockVersion == Stock.Version) { return pages; }
        string data = EncodeSnapshot();
        int count = (data.Length + SnapshotPageSize - 1) / SnapshotPageSize;
        pages = new string[count];
        for (int i = 0; i < count; i++)
        {
            int start = i * SnapshotPageSize;
            pages[i] = data.Substring(start, Math.Min(SnapshotPageSize, data.Length - start));
        }
        capturedRevision = revision;
        capturedStockVersion = Stock.Version;
        return pages;
    }

    private void ResendState()
    {
        if (Timing.TotalTime < nextRefresh) { return; }
        nextRefresh = Timing.TotalTime + 0.5;
        PublishState();
    }

    partial void PublishPresets()
    {
        if (GameMain.Server == null) { return; }
        Item.CreateServerEvent(this, CapturePresets());
    }

    private static PresetListSnapshot CapturePresets() => new(0, MagazinePresetLibrary.Snapshot()
        .Select(p => new PresetSnapshot(p.Name, p.Start, p.Main, p.End, p.AutoRepeat)).ToArray());

    public void ServerEventWrite(IWriteMessage msg, Client client, NetEntityEvent.IData extraData = null!)
    {
        if (TryExtractEventData<ReportEvent>(extraData, out var report))
        {
            if (report.Owner != client?.SessionId) { msg.WriteByte(3); return; }
            msg.WriteByte(2);
            msg.WriteInt32(report.Result.Completed);
            msg.WriteInt32(report.Result.Skipped);
            msg.WriteInt32(report.Result.Rounds);
            msg.WriteInt32(report.Result.Retained);
            msg.WriteBoolean(report.Stale);
            return;
        }
        // Kind 1 is the arrangement (preset) list; it is only sent when presets change.
        if (TryExtractEventData<PresetListSnapshot>(extraData, out var presets))
        {
            msg.WriteByte(1);
            msg.WriteUInt32(presets.Revision);
            msg.WriteUInt16((ushort)presets.Presets.Length);
            foreach (var preset in presets.Presets)
            {
                msg.WriteString(preset.Name);
                WriteRuns(msg, preset.Start);
                WriteRuns(msg, preset.Main);
                WriteRuns(msg, preset.End);
                msg.WriteBoolean(preset.AutoRepeat);
            }
            return;
        }

        static void WriteRuns(IWriteMessage msg, AmmoRun[] runs)
        {
            msg.WriteByte((byte)Math.Min(runs.Length, AmmoPlan.MaxGroups));
            foreach (var run in runs.Take(AmmoPlan.MaxGroups))
            {
                msg.WriteString(run.Id);
                msg.WriteUInt16((ushort)run.Count);
            }
        }
        var page = ExtractEventData<SnapshotPage>(extraData);
        msg.WriteByte(0);
        msg.WriteUInt32(revision);
        // Write the current capture, not a copy taken when the event was queued: several queued events of the same
        // index then all carry the newest state instead of a backlog of stale snapshots.
        var current = CapturePages();
        msg.WriteInt32(page.Index);
        msg.WriteInt32(current.Length);
        msg.WriteString(page.Index < current.Length ? current[page.Index] : "");
    }

    public void ServerEventRead(IReadMessage msg, Client client)
    {
        var request = ReadRequest(msg);
        if (!Item.CanClientAccess(client)) { return; }
        if (request == null) { ResendState(); return; }
        var command = request.Command;
        if (command is Command.SavePreset or Command.DeletePreset or Command.MovePreset)
        {
            // Preset edits do not consume stock, but they still need resolvable projectile ids.
            if (!ApplyPresetCommand(command, request.Plan, request.Name, request.Index, request.Start, request.End)) { PublishState(); }
            return;
        }
        if (command == Command.Refresh)
        {
            if (Timing.TotalTime >= nextRefresh)
            {
                nextRefresh = Timing.TotalTime + 0.5;
                PublishState();
                PublishPresets();
            }
            return;
        }
        if (command is Command.Load or Command.LoadAll or Command.Unload or Command.UnloadAll)
        {
            bool stale = request.Revision != revision;
            if (stale) { ResendState(); }
            var result = ApplyRackRequest(request);
            Item.CreateServerEvent(this, new ReportEvent(client.SessionId, result, stale, revision));
            return;
        }
        if (request.Revision != revision || command != Command.Withdraw ||
            request.Plan.Length != 1 || request.Plan[0].Count != 1 || !TryWithdraw(request.Plan[0].Id)) { ResendState(); }
    }
}

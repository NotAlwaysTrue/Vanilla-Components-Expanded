using System.Xml.Linq;
using Barotrauma.Items.Components;
using Barotrauma.Networking;

namespace VCE_VirtualizedMagazine;

public sealed partial class AmmoLoader : ItemComponent, IServerSerializable, IClientSerializable
{
    public AmmoStock Stock { get; private set; } = new();
    private ItemContainer? inputContainer, targetContainer, outputContainer;
    private XElement? invalidStock;
    private uint revision;
    private float scanTimer;
    private readonly List<(ushort Id, uint Version)> observedRack = [];
    private int targetSlot = 0;

    [Serialize(0, IsPropertySaveable.No)]
    public int InputContainerIndex { get; set; }

    [Serialize(2, IsPropertySaveable.No)]
    public int TargetContainerIndex { get; set; } = 2;

    [Serialize(1, IsPropertySaveable.No)]
    public int OutputContainerIndex { get; set; } = 1;

    [Serialize(false, IsPropertySaveable.No)]
    public bool UseSupplyStorage { get; set; }

    [Serialize("", IsPropertySaveable.No)]
    public string TextPrefix { get; set; } = "";

    public VirtualizedMagazine? Target => targetContainer?.Inventory?.GetItemAt(TargetSlot) is { Removed: false, IsInRemoveQueue: false } target
        ? target.GetComponent<VirtualizedMagazine>() : null;
    /// <summary>Local rack selection. Single-target requests carry the item ID.</summary>
    public int TargetSlot => TargetSlotCount <= 0 ? 0 : Math.Clamp(targetSlot, 0, TargetSlotCount - 1);
    public int TargetSlotCount => targetContainer?.Inventory?.Capacity ?? 0;
    public ItemContainer? InputContainer => inputContainer;
    public ItemContainer? TargetContainer => targetContainer;
    public ItemContainer? OutputContainer => outputContainer;
    public uint StateRevision => revision;
    private bool IsAuthority => GameMain.NetworkMember is not { IsClient: true };
    public bool Ready => invalidStock == null && inputContainer != null && targetContainer != null &&
        inputContainer != targetContainer && !Item.Removed && !Item.IsInRemoveQueue && Item.Condition > 0;

    public AmmoLoader(Item item, ContentXElement element) : base(item, element)
    {
        IsActive = true;
    }

    public override void OnItemLoaded()
    {
        var containers = Item.GetComponents<ItemContainer>().ToArray();
        inputContainer = containers.ElementAtOrDefault(InputContainerIndex);
        targetContainer = containers.ElementAtOrDefault(TargetContainerIndex);
        outputContainer = containers.ElementAtOrDefault(OutputContainerIndex);
        if (outputContainer == inputContainer || outputContainer == targetContainer) { outputContainer = null; }
        // The target container may be a magazine rack: the player picks which slot feeds the machine.
        int targetCapacity = targetContainer?.Inventory?.Capacity ?? 0;
        if (containers.Length < 3 || inputContainer == null || inputContainer == targetContainer || targetCapacity < 1)
        {
            inputContainer = targetContainer = null;
            VanillaComponentsExpanded.VCEPlugin.DebugConsole.AddWarning(
                $"AmmoLoader on {Item.Prefab.Identifier} needs three ItemContainers with separate input and non-empty target.");
        }
        InitClient();
    }

    partial void InitClient();

    public static bool IsProjectile(string id) =>
        ElementHelper.GetFirstComponentElementByID<Projectile>(id.ToIdentifier()) != null;

    public static bool IsCompatible(VirtualizedMagazine? magazine, string id) =>
        IsProjectile(id) && (magazine == null || magazine.IsAmmoCompatible(id.ToIdentifier()));

    public static ItemPrefab? FindWithdrawalPackage(string id)
    {
        if (!IsProjectile(id)) { return null; }
        var identifier = id.ToIdentifier();
        return FindWithdrawalPackages([identifier]).GetValueOrDefault(identifier);
    }

    /// <summary>
    /// Resolves the withdrawal package prefab for every given ammo type in a single pass over the prefab list. The UI
    /// asks for one package per stock tile, so calling the single-id overload per tile scanned every prefab once per
    /// tile - with a large stock that is the same work as the whole prefab list times the number of ammo types.
    /// </summary>
    private static Dictionary<Identifier, ItemPrefab> FindWithdrawalPackages(HashSet<Identifier> ammo)
    {
        var packages = new Dictionary<Identifier, ItemPrefab>();
        if (ammo.Count == 0) { return packages; }
        var packageTag = "vceammopackage".ToIdentifier();
        foreach (var prefab in ItemPrefab.Prefabs)
        {
            if (!float.IsFinite(prefab.Health) || prefab.Health < 1 || prefab.Health >= int.MaxValue) { continue; }
            if (!prefab.Tags.Contains(packageTag) || prefab.ConfigElement == null) { continue; }
            Identifier id = Identifier.Empty;
            bool foundStorage = false, hasContainer = false;
            foreach (var element in prefab.ConfigElement.Elements())
            {
                string name = element.Name.ToString();
                if (name.Equals(nameof(ItemContainer), StringComparison.OrdinalIgnoreCase)) { hasContainer = true; break; }
                if (!foundStorage && name.Equals(nameof(VirtualizedAmmoStorage), StringComparison.OrdinalIgnoreCase))
                {
                    id = element.GetAttributeIdentifier("ProjectileIdentifier", Identifier.Empty);
                    foundStorage = true;
                }
            }
            if (!foundStorage || hasContainer || !ammo.Contains(id) || !IsProjectile(id.Value)) { continue; }
            if (!packages.TryGetValue(id, out var best) || prefab.Health > best.Health ||
                (prefab.Health == best.Health && string.CompareOrdinal(prefab.Identifier.Value, best.Identifier.Value) < 0))
            { packages[id] = prefab; }
        }
        return packages;
    }

    private string WithdrawalProblem(string id, ItemPrefab? package)
    {
        if (!Ready || Item.Removed || Item.IsInRemoveQueue) { return "unavailable"; }
        if (outputContainer?.Inventory == null) { return "nooutput"; }
        if (package == null) { return "nopackage"; }
        int available = WithdrawalAmount(id);
        if (available < 1) { return "notenough"; }
        return outputContainer.Inventory.CanProbablyBePut(package, Math.Min(available, (int)package.Health), quality: 0)
            ? "withdraw" : "outputfull";
    }

    private bool TryWithdraw(string id)
    {
        if (!IsAuthority) { return false; }
        if (RefreshSupplies()) { Changed(); }
        var package = FindWithdrawalPackage(id);
        if (WithdrawalProblem(id, package) != "withdraw" || Entity.Spawner is not { Removed: false } spawner)
        { return false; }
        var inventory = outputContainer!.Inventory;
        if (spawner.IsInSpawnQueue(info => info is EntitySpawner.ItemSpawnInfo pending && pending.Inventory == inventory))
        { return false; }
        int requested = Math.Min(WithdrawalAmount(id), (int)package!.Health);
        // Charge only after the queued item reaches the output, using the then-current supplies.
        spawner.AddItemToSpawnQueue(package, inventory, condition: requested, quality: 0, spawnIfInventoryFull: false,
            onSpawned: spawned =>
            {
                if (RefreshSupplies()) { Changed(); }
                int amount = Math.Min(requested, WithdrawalAmount(id));
                var demand = new Dictionary<string, int> { [id] = amount };
                var quote = UseSupplyStorage ? QuoteSupply(demand) : new SupplyQuote(demand, [], Stock.CanTake(demand));
                bool delivered = false;
                try
                {
                    if (Ready && !Item.Removed && !Item.IsInRemoveQueue && !spawned.Removed && !spawned.IsInRemoveQueue &&
                        spawned.ParentInventory == inventory && outputContainer?.Inventory == inventory &&
                        spawned.GetComponent<VirtualizedAmmoStorage>()?.AmmoIdentifier == id.ToIdentifier() &&
                        !spawned.ContainedItems.Any() && amount > 0)
                    {
                        spawned.Condition = amount;
                        delivered = (double)spawned.Condition == amount && TryPrepareSupplyDebit(quote, out var debits) &&
                            TryCommitSupplyDebit(quote, debits);
                    }
                }
                catch (Exception e)
                {
                    VanillaComponentsExpanded.VCEPlugin.DebugConsole.AddWarning($"AmmoLoader package delivery failed: {e.Message}");
                }
                if (delivered) { RefreshSupplies(); Changed(); }
                else
                {
                    try { spawned.Condition = 0; }
                    finally { spawner.AddItemToRemoveQueue(spawned); }
                }
            });
        return true;
    }

    public override void Update(float deltaTime, Camera cam)
    {
        if (!IsAuthority) { return; }
#if CLIENT
        if (Screen.Selected == GameMain.SubEditorScreen) { return; }
#endif
        scanTimer -= deltaTime;
        if (scanTimer > 0) { return; }
        scanTimer = 0.25f;
        bool changed = RefreshSupplies();
        if (Ready && !supplyError && Entity.Spawner is { Removed: false } spawner)
        {
            foreach (var source in inputContainer!.Inventory.AllItems.ToArray())
            {
                if (supplyByItem.ContainsKey(source)) { continue; }
                var package = source.GetComponent<VirtualizedAmmoStorage>();
                if (package == null || source.Removed || source.IsInRemoveQueue) { continue; }
                string id = package.AmmoIdentifier.Value;
                if (!IsProjectile(id) || source.ContainedItems.Any()) { continue; }
                if (source.Condition <= 0) { spawner.AddItemToRemoveQueue(source); continue; }
                int amount = (int)source.Condition;
                if (UseSupplyStorage)
                {
                    if (amount < 1 || !TryPrepareReturn(new Dictionary<string, int> { [id] = amount }, out var stored, out var credits)) { continue; }
                    credits.Add((source, source.Condition, source.Condition - amount));
                    if (!TryApplySupplyChanges(credits)) { continue; }
                    Stock.TryAdd(stored);
                    if (source.Condition == 0) { spawner.AddItemToRemoveQueue(source); }
                    RefreshSupplies();
                    changed = true;
                    continue;
                }
                if (!Stock.TryAdd(new Dictionary<string, int> { [id] = amount })) { continue; }
                // Zero the saved VCE storage before queuing removal, so it cannot be deposited twice.
                source.Condition = 0;
                spawner.AddItemToRemoveQueue(source);
                changed = true;
            }
        }
        if (changed || ObserveRack()) { Changed(); }
    }

    // A player may inspect any slot. Detect changes across the rack without copying its round stacks.
    private bool ObserveRack()
    {
        int index = 0;
        bool changed = false;
        if (targetContainer?.Inventory is { } rack)
        {
            foreach (var entry in rack.AllItems)
            {
                if (entry.GetComponent<VirtualizedMagazine>() is not { } mag) { continue; }
                var state = (entry.ID, mag.RoundsVersion);
                if (index == observedRack.Count) { observedRack.Add(state); changed = true; }
                else if (observedRack[index] != state) { observedRack[index] = state; changed = true; }
                index++;
            }
        }
        if (index < observedRack.Count)
        {
            observedRack.RemoveRange(index, observedRack.Count - index);
            changed = true;
        }
        return changed;
    }

    /// <summary>The freshly loaded magazine is moved to the output container so the player can take it out.</summary>
    private void TryMoveLoadedMagazineToOutput(VirtualizedMagazine magazine)
    {
        var inventory = outputContainer?.Inventory;
        var item = magazine.Item;
        if (!IsAuthority || inventory == null || item.Removed || item.IsInRemoveQueue ||
            item.ParentInventory != targetContainer?.Inventory || !inventory.CanBePut(item))
        {
            return;
        }
        inventory.TryPutItem(item, user: null, createNetworkEvent: true);
    }

    private readonly record struct RackResult(int Completed, int Skipped, int Rounds, int Retained);

    private IEnumerable<VirtualizedMagazine> RackMagazines() =>
        targetContainer?.Inventory?.AllItems.Where(i => !i.Removed && !i.IsInRemoveQueue)
            .Select(i => i.GetComponent<VirtualizedMagazine>()).OfType<VirtualizedMagazine>().Distinct() ?? [];

    // Preview demand before spending anything. A shared pool is priced once across all eligible slots.
    private (int Eligible, int Rounds, Dictionary<string, int> Demand) RackDemand(
        IReadOnlyList<AmmoRun> start, IReadOnlyList<AmmoRun> main, IReadOnlyList<AmmoRun> end, bool repeat)
    {
        int count = 0, rounds = 0;
        var demand = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        foreach (var magazine in RackMagazines())
        {
            var fitting = AmmoPlan.Fit(start, main, end, repeat, magazine.MaxSize - magazine.LoadedCount);
            if (fitting.Length == 0) { continue; }
            var needed = AmmoStock.Count(fitting);
            if (needed.Keys.Any(id => !IsCompatible(magazine, id))) { continue; }
            count++;
            rounds += fitting.Length;
            foreach (var pair in needed) { demand[pair.Key] = demand.GetValueOrDefault(pair.Key) + pair.Value; }
        }
        return (count, rounds, demand);
    }

    // Selection is local to each client. Resolve a single request against this rack's current contents,
    // and snapshot a batch before successful moves can change the inventory being enumerated.
    private RackResult ProcessRack(bool unload, bool all, ushort targetId, AmmoRun[] start, AmmoRun[] main,
        AmmoRun[] end, bool repeat)
    {
        if (!IsAuthority || !Ready || (!unload && !AmmoPlan.ValidSections(start, main, end))) { return default; }
        var rack = targetContainer!.Inventory;
        var targets = RackMagazines().Where(m => all || m.Item.ID == targetId).ToArray();
        int completed = 0, rounds = 0, retained = 0;
        bool changed = RefreshSupplies();
        foreach (var magazine in targets)
        {
            if (!Ready || magazine.Item.ParentInventory != rack || magazine.Item.Removed || magazine.Item.IsInRemoveQueue) { continue; }
            int before = magazine.LoadedCount;
            if (unload)
            {
                if (before == 0 || !CommitUnload(magazine)) { continue; }
            }
            else
            {
                var fitting = AmmoPlan.Fit(start, main, end, repeat, magazine.MaxSize - before);
                if (fitting.Length == 0 || !CommitLoad(magazine, fitting)) { continue; }
                TryMoveLoadedMagazineToOutput(magazine);
                if (magazine.Item.ParentInventory == rack) { retained++; }
            }
            completed++;
            rounds += Math.Abs(magazine.LoadedCount - before);
            if (UseSupplyStorage) { RefreshSupplies(); }
        }
        if (changed || completed > 0) { Changed(); }
        return new(completed, targets.Length - completed, rounds, retained);
    }

    private bool CommitLoad(VirtualizedMagazine magazine, string[] fitting)
    {
        var demand = AmmoStock.Count(fitting);
        if (demand.Keys.Any(id => !IsCompatible(magazine, id))) { return false; }
        var quote = QuoteSupply(demand);
        if (!TryPrepareSupplyDebit(quote, out var debits)) { return false; }
        var original = magazine.LoadedAmmoIdentifiersArray;
        var toLoad = new List<Identifier>(fitting.Length);
        for (int i = fitting.Length - 1; i >= 0; i--) { toLoad.Add(fitting[i].ToIdentifier()); }
        try { magazine.LoadAmmoArray(ref toLoad); }
        catch (Exception e)
        {
            RestoreMagazine(magazine, original);
            VanillaComponentsExpanded.VCEPlugin.DebugConsole.AddWarning($"AmmoLoader load rolled back: {e.Message}");
            return false;
        }
        if (toLoad.Count != 0)
        {
            RestoreMagazine(magazine, original);
            return false;
        }
        if (!TryCommitSupplyDebit(quote, debits))
        {
            RestoreMagazine(magazine, original);
            return false;
        }
        return true;
    }

    private bool CommitUnload(VirtualizedMagazine magazine)
    {
        var returned = AmmoStock.Count(magazine.LoadedAmmoIdentifiers.Select(id => id.Value));
        if (!TryPrepareReturn(returned, out var stored, out var credits)) { return false; }
        var original = magazine.LoadedAmmoIdentifiersArray;
        try { magazine.UnLoadAmmoArray(out _); }
        catch (Exception e)
        {
            RestoreMagazine(magazine, original);
            VanillaComponentsExpanded.VCEPlugin.DebugConsole.AddWarning($"AmmoLoader unload rolled back: {e.Message}");
            return false;
        }
        if (!TryApplySupplyChanges(credits))
        {
            RestoreMagazine(magazine, original);
            return false;
        }
        Stock.TryAdd(stored);
        return true;
    }

    private static void RestoreMagazine(VirtualizedMagazine magazine, Identifier[] rounds)
    {
        magazine.LoadedAmmoIdentifiers.Clear();
        try { magazine.LoadedAmmoIdentifiersArray = rounds; }
        catch (Exception e)
        {
            VanillaComponentsExpanded.VCEPlugin.DebugConsole.AddWarning($"AmmoLoader restored rounds; projectile refresh failed: {e.Message}");
        }
    }

    private void Changed()
    {
        revision++;
        ObserveRack();
        PublishState();
    }

    /// <summary>
    /// A preset edit is published as soon as it is applied, on the command path and on the authority's own UI path
    /// alike. Nothing is written to disk here: the files are only touched by <see cref="MagazinePresetLibrary.Save" />
    /// and <see cref="MagazinePresetLibrary.Load" />, which the game save/load hooks call.
    /// </summary>
    private void PresetChanged()
    {
        Changed();
        PublishPresets();
    }

    partial void PublishState();

    public override XElement Save(XElement parentElement)
    {
        var saved = base.Save(parentElement);
        saved.Add(invalidStock == null ? Stock.Save() : new XElement(invalidStock));
        return saved;
    }

    public override void Load(ContentXElement element, bool usePrefabValues, IdRemap idRemap, bool isItemSwap)
    {
        // Old submarine saves must not override the prefab's current container order.
        var containerIndices = (InputContainerIndex, TargetContainerIndex, OutputContainerIndex);
        base.Load(element, usePrefabValues, idRemap, isItemSwap);
        (InputContainerIndex, TargetContainerIndex, OutputContainerIndex) = containerIndices;
        var saved = element?.Element.Element("Stock");
        try { Stock.Load(saved); invalidStock = null; }
        catch (Exception e) when (e is FormatException or OverflowException)
        {
            invalidStock = saved == null ? null : new XElement(saved);
            VanillaComponentsExpanded.VCEPlugin.DebugConsole.AddWarning($"AmmoLoader stock preserved but disabled: {e.Message}");
        }
    }

    // Value 7 was the shared slot selector. Never reinterpret a previous client's selection as a batch.
    private enum Command : byte { Refresh, Load, Unload, Withdraw, SavePreset, DeletePreset, MovePreset, LoadAll = 8, UnloadAll }
    /// <summary>Load and save requests carry the authored sections. Index is the repeat flag for these commands.</summary>
    private sealed record Request(Command Command, uint Revision, ushort Target, AmmoRun[] Plan, string Name = "",
        int Index = 0, AmmoRun[]? Start = null, AmmoRun[]? End = null) : IEventData;

    private RackResult ApplyRackRequest(Request request)
    {
        if (request.Revision != revision || request.Index is not (0 or 1) ||
            request.Command is not (Command.Load or Command.LoadAll or Command.Unload or Command.UnloadAll)) { return default; }
        return ProcessRack(request.Command is Command.Unload or Command.UnloadAll,
            request.Command is Command.LoadAll or Command.UnloadAll, request.Target,
            request.Start ?? [], request.Plan, request.End ?? [], request.Index == 1);
    }

    private static void WriteRequest(IWriteMessage msg, Request request)
    {
        msg.WriteByte((byte)request.Command);
        msg.WriteUInt32(request.Revision);
        msg.WriteUInt16(request.Target);
        // Send the authored sections, never a fully expanded repetition.
        WriteRuns(msg, request.Start ?? []);
        WriteRuns(msg, request.Plan);
        WriteRuns(msg, request.End ?? []);
        msg.WriteString(request.Name ?? "");
        msg.WriteInt32(request.Index);

        static void WriteRuns(IWriteMessage msg, AmmoRun[] runs)
        {
            msg.WriteByte((byte)Math.Min(runs.Length, AmmoPlan.MaxGroups));
            foreach (var run in runs.Take(AmmoPlan.MaxGroups))
            {
                msg.WriteUInt32(ItemPrefab.FindByIdentifier(run.Id.ToIdentifier())?.UintIdentifier ?? 0);
                msg.WriteUInt16((ushort)run.Count);
            }
        }
    }

    private static Request? ReadRequest(IReadMessage msg)
    {
        var command = (Command)msg.ReadByte();
        uint expectedRevision = msg.ReadUInt32();
        ushort targetId = msg.ReadUInt16();
        bool valid = true;
        // Load and save requests carry the compact authored sections.
        var start = ReadRuns(msg, ref valid);
        var plan = ReadRuns(msg, ref valid);
        var end = ReadRuns(msg, ref valid);
        string name = msg.ReadString();
        int index = msg.ReadInt32();

        return valid ? new Request(command, expectedRevision, targetId, plan, name, index, start, end) : null;

        static AmmoRun[] ReadRuns(IReadMessage msg, ref bool valid)
        {
            int count = msg.ReadByte();
            var runs = new List<AmmoRun>(count);
            if (count > AmmoPlan.MaxGroups) { valid = false; }
            for (int i = 0; i < count; i++)
            {
                uint prefabId = msg.ReadUInt32();
                int amount = msg.ReadUInt16();
                if (ItemPrefab.Prefabs.Find(p => p.UintIdentifier == prefabId) is { } prefab) { runs.Add(new(prefab.Identifier.Value, amount)); }
                else { valid = false; }
            }
            return runs.ToArray();
        }
    }

    private sealed record PresetSnapshot(string Name, AmmoRun[] Start, AmmoRun[] Main, AmmoRun[] End, bool AutoRepeat);
    /// <summary>Presets travel on their own event so stock updates never re-sync the arrangement list.</summary>
    private sealed record PresetListSnapshot(uint Revision, PresetSnapshot[] Presets) : IEventData;

    partial void PublishPresets();

    /// <summary>Applies one preset edit. The server owns the list; singleplayer applies it directly.</summary>
    private bool ApplyPresetCommand(Command command, AmmoRun[] plan, string name, int index,
        AmmoRun[]? start = null, AmmoRun[]? end = null)
    {
        if (!IsAuthority) { return false; }
        bool applied = command switch
        {
            // SavePreset uses the existing command argument for the repeat flag.
            Command.SavePreset => index is 0 or 1 && (start ?? []).Concat(plan).Concat(end ?? []).All(r => IsProjectile(r.Id))
                && MagazinePresetLibrary.Create(name, start ?? [], plan, end ?? [], index == 1) != null,
            Command.DeletePreset => MagazinePresetLibrary.Find(name) is { } removed && MagazinePresetLibrary.Remove(removed),
            Command.MovePreset => MagazinePresetLibrary.Find(name) is { } moved && MagazinePresetLibrary.Move(moved, index),
            _ => false
        };
        // The list goes out immediately; the preset files stay untouched until the game itself saves.
        if (applied) { PresetChanged(); }
        return applied;
    }
}

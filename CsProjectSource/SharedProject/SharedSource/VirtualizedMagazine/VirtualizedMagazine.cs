using Barotrauma;
using Barotrauma.Items.Components;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Globalization;
using System.Linq;
using System.Xml.Linq;

namespace VCE_VirtualizedMagazine
{
    public static class ElementHelper
    {
        public static Dictionary<Identifier, ItemPrefab> ChachedPrefabs = new();

        internal static void ClearCache()
        {
            ChachedPrefabs.Clear();
            ChachedElements.Clear();
        }

        public static ItemPrefab GetItemPrefab(Identifier id)
        {
            ItemPrefab returnval;
            if (!ChachedPrefabs.TryGetValue(id, out returnval))
            {
                if (ItemPrefab.Prefabs.TryGet(id, out returnval))
                {
                    ChachedPrefabs.Add(id, returnval);
                }
            }
            return returnval;
        }

        public static IEnumerable<ContentXElement> GetComponentsElementByID<T>(Identifier id) where T : ItemComponent
        {
            ItemPrefab prefab = MapEntityPrefab.FindByIdentifier(id) as ItemPrefab;

            if (prefab == null) { yield break; }

            foreach (var subElement in prefab.ConfigElement.Elements())
            {
                if (subElement.Name.ToString().Equals(typeof(T).Name, StringComparison.OrdinalIgnoreCase))
                {
                    yield return subElement;
                }
            }
        }

        public static Dictionary<(Identifier, Type, int), ContentXElement> ChachedElements = new();
        public static ContentXElement GetComponentElementByID<T>(Identifier id, int index) where T : ItemComponent
        {
            if (id == null) { return null; }
            ;
            if (ChachedElements.TryGetValue((id, typeof(T), index), out var output))
            {
                return output;
            }

            ItemPrefab prefab = GetItemPrefab(id);
            if (prefab == null) { return null; }

            int count = -1;
            foreach (var subElement in prefab.ConfigElement.Elements())
            {
                if (subElement.Name.ToString().Equals(typeof(T).Name, StringComparison.OrdinalIgnoreCase))
                {
                    count++;
                }
                if (count == index)
                {
                    ChachedElements.Add((id, typeof(T), index), subElement);
                    return subElement;
                }
            }
            return null;
        }

        public static ContentXElement GetFirstComponentElementByID<T>(Identifier id) where T : ItemComponent
        {
            return GetComponentElementByID<T>(id, 0);
        }
    }
    /// <summary>
    /// Tags added automatically to every item that carries the component (instance tag) and to every prefab
    /// that declares it (prefab tag).
    /// Runtime container filtering (ItemContainer.CanBeContained -> RelatedItem.MatchesItem(Item) -> Item.HasTag)
    /// reads the instance tag set, while the prefab-based pre-checks (sub-editor drag pre-check,
    /// Inventory.CanBePutInSlot(ItemPrefab), RelatedItem.MatchesItem(ItemPrefab)) only read Prefab.Tags - both
    /// sides are needed.
    /// Item.Tags (the string property) rebuilds the instance set from scratch, so it is re-applied in OnItemLoaded.
    /// </summary>
    public static class VirtualizedTags
    {
        public static readonly Identifier Magazine = new Identifier("VCE_VirtualizedMagazine");
        public static readonly Identifier AmmoStorage = new Identifier("VCE_VirtualizedAmmoStorage");

        public static void Add(Item item, Identifier tag)
        {
            if (item == null) { return; }
            if (item.tags == null) { item.tags = new HashSet<Identifier>(); }
            item.tags.Add(tag);
        }

        public static void AddToPrefab(ItemPrefab prefab, Identifier tag)
        {
            if (prefab == null || prefab.tags == null || prefab.tags.Contains(tag)) { return; }
            prefab.tags = prefab.tags.Add(tag);
        }

        /// <summary>
        /// Tags every item prefab whose XML declares a VirtualizedMagazine / VirtualizedAmmoStorage component,
        /// so prefab-based checks accept the items before any instance exists. Idempotent; call once after content load.
        /// </summary>
        public static void ApplyPrefabTags()
        {
            foreach (ItemPrefab prefab in ItemPrefab.Prefabs)
            {
                if (prefab == null || prefab.ConfigElement == null) { continue; }

                foreach (var element in prefab.ConfigElement.Elements())
                {
                    string name = element.Name.ToString();
                    if (name.Equals(nameof(VirtualizedMagazine), StringComparison.OrdinalIgnoreCase))
                    {
                        AddToPrefab(prefab, Magazine);
                    }
                    else if (name.Equals(nameof(VirtualizedAmmoStorage), StringComparison.OrdinalIgnoreCase))
                    {
                        AddToPrefab(prefab, AmmoStorage);
                    }
                }
            }

            // Variants inherit the components of their base prefab without repeating the elements in their own XML.
            foreach (ItemPrefab prefab in ItemPrefab.Prefabs)
            {
                if (prefab == null || prefab.VariantOf.IsEmpty) { continue; }
                if (!ItemPrefab.Prefabs.TryGet(prefab.VariantOf, out ItemPrefab basePrefab) || basePrefab?.tags == null) { continue; }
                if (basePrefab.tags.Contains(Magazine)) { AddToPrefab(prefab, Magazine); }
                if (basePrefab.tags.Contains(AmmoStorage)) { AddToPrefab(prefab, AmmoStorage); }
            }
        }
    }

    public partial class VirtualizedMagazine : ItemContainer, Barotrauma.Networking.IServerSerializable, Barotrauma.Networking.IClientSerializable
    {
        private const string containerXML =
            "<ItemContainer hideitems=\"true\" capacity=\"1\" SpawnWithId=\"VCE_VirtualizedProjectile\" drawinventory=\"false\" canbeselected=\"false\" ShowConditionInContainedStateIndicator=\"true\" removecontaineditemsondeconstruct=\"true\" containedstateindicatorstyle=\"bullet\">" +
                "<Containable items=\"VCE_VirtualizedProjectile\" />" +
            "</ItemContainer>";
        private static readonly ContentXElement containerContentXElement = new(null, XElement.Parse(containerXML));
        private static readonly Identifier virtprojID = new("VCE_VirtualizedProjectile");
        private const int RoundsPerPage = 128;
        private bool poppedSinceRefresh;

        public Stack<Identifier> LoadedAmmoIdentifiers
        {
            get; private set;
        } = new();

        [Serialize("", IsPropertySaveable.Yes, alwaysUseInstanceValues: true)]
        public Identifier[] LoadedAmmoIdentifiersArray
        {
            get
            {
                var data = LoadedAmmoIdentifiers.ToArray();
                Array.Reverse(data);
                return data;
            }
            set
            {
                var data = value?.ToList() ?? [];
                LoadedAmmoIdentifiers.Clear();
                LoadAmmoArray(ref data);
            }
        }


        public int LoadedCount
        {
            get => LoadedAmmoIdentifiers.Count;
        }

        /// <summary>
        /// Bumped whenever the loaded round list may have changed. Consumers that only need "did it change" compare
        /// this counter instead of copying and comparing the whole stack (up to <see cref="MaxSize" /> rounds).
        /// </summary>
        public uint RoundsVersion
        {
            get; private set;
        }

        public Identifier TopIdentifier
        {
            get
            {
                LoadedAmmoIdentifiers.TryPeek(out var result);
                return result;
            }
        }

        public int MaxSize
        {
            get => (int)Item.MaxCondition;
        }

        public ImmutableHashSet<Identifier> AllowedAmmoTags
        {
            get; private set;
        }

        /// <summary>Base seconds per round when this magazine receives a manual transfer.</summary>
        public float TransferTimePerRound { get; }

        public VirtualizedMagazine(Item item, ContentXElement element) : base(item, containerContentXElement)
        {
            TransferTimePerRound = RoundTransfer.ReadSeconds(element, nameof(TransferTimePerRound), 1f);
            var ammoarray = element.GetAttributeIdentifierArray("ProjectileIdentifiers", []).ToList();
            AllowedAmmoTags = element.GetAttributeIdentifierArray("AllowedAmmoTags", []).ToImmutableHashSet();
            AlwaysContainedItemsSpawned = element.GetAttributeBool("UseAsAmmoStorage", false);
            UpdateWhenBroken = true;
            PushAmmoArray(ref ammoarray);
            item.Condition = LoadedAmmoIdentifiers.Count;
            VirtualizedTags.Add(item, VirtualizedTags.Magazine);
        }

        /// <summary>
        /// Clear ammo stack and push new ammo to stack.
        /// </summary>
        /// <param name="inarray">The ammo array you want to load, also hold rejected ones after loading is completed</param>
        /// <param name="outarray">The ammo array ejected</param>
        public void ReLoadAmmoArray(ref List<Identifier> inarray, out List<Identifier> outarray)
        {
            UnLoadAmmoArray(out outarray);
            PushAmmoArray(ref inarray);
        }

        public void UnLoadAmmoArray(out List<Identifier> outarray)
        {
            outarray = LoadedAmmoIdentifiersArray.ToList();
            LoadedAmmoIdentifiers.Clear();
            UpdateAmmoData(Inventory.FindItemByIdentifier(virtprojID));
        }

        /// <summary>
        /// Load ammo list to stack
        /// </summary>
        /// <param name="inarray">The ammo array you want to load, also hold rejected ones after loading is completed</param>
        public void LoadAmmoArray(ref List<Identifier> inarray)
        {
            List<Identifier> outarray = new();
            foreach (var id in inarray)
            {
                if (IsAmmoCompatible(id) && LoadedAmmoIdentifiers.Count < MaxSize)
                {
                    LoadedAmmoIdentifiers.Push(id);

                }
                else
                {
                    outarray.Add(id);
                }
            }
            inarray = outarray;
            if (Inventory == null) { return; }
            UpdateAmmoData(Inventory.FindItemByIdentifier(virtprojID));
        }

        public void PushAmmoArray(ref List<Identifier> inarray) => LoadAmmoArray(ref inarray);

        public bool IsAmmoCompatible(Identifier id) =>
            ElementHelper.GetItemPrefab(id) is { } prefab &&
            ElementHelper.GetFirstComponentElementByID<Projectile>(id) != null &&
            (AllowedAmmoTags.Count == 0 || PrefabHasTag(prefab, AllowedAmmoTags));

        public override void Update(float deltaTime, Camera cam)
        {
#if SERVER
            FlushPendingAmmoState();
#elif CLIENT
            UpdateAmmoSync();
#endif
            if (transfer != null && !transfer.Advance(deltaTime)) { transfer = null; }
            if (!string.IsNullOrEmpty(SpawnWithId) && !AlwaysContainedItemsSpawned)
            {
                SpawnAlwaysContainedItems();
            }

            if (item.ParentInventory is CharacterInventory ownerInventory)
            {
                SetContainedItemPositionsIfNeeded();
            }
            else if (item.body != null && item.body.Enabled)
            {
                if (item.body.FarseerBody.Awake)
                {
                    SetContainedItemPositionsIfNeeded();
                }
            }

            foreach (ActiveContainedItem activeContainedItem in activeContainedItems)
            {
                if (!ShouldApplyEffects(activeContainedItem)) { continue; }

                StatusEffect effect = activeContainedItem.StatusEffect;
                effect.Apply(ActionType.OnActive, deltaTime, item, targets);
                effect.Apply(ActionType.OnContaining, deltaTime, item, targets);
                if (item.GetComponent<Wearable>() is Wearable { IsActive: true })
                {
                    effect.Apply(ActionType.OnWearing, deltaTime, item, targets);
                }
            }
        }

        public static bool PrefabHasTag(ItemPrefab prefab, IEnumerable<Identifier> tags)
        {
            foreach (Identifier tag in tags)
            {
                if (prefab.Tags.Contains(tag)) { return true; }
            }
            return false;
        }

        public override bool Use(float deltaTime, Character character = null)
        {
            if (!LoadedAmmoIdentifiers.TryPop(out _)) { return false; }
            poppedSinceRefresh = true;
            UpdateAmmoData(Inventory.FindItemByIdentifier(virtprojID));
            return true;
        }

        public bool UpdateAmmoData(Item? item = null)
        {
            bool topPop = poppedSinceRefresh;
            poppedSinceRefresh = false;
            RoundsVersion++;
            SyncAmmoState(topPop);
            Item.Condition = LoadedAmmoIdentifiers.Count;
            // Refilling an empty magazine in the editor can leave vanilla's full-condition flag stale.
            // Inventory stacking checks that flag even when the round count already matches capacity.
            if (!Item.IsFullCondition && Item.Condition == Item.MaxCondition)
            {
                Item.RecalculateConditionValues();
            }
            var proxy = item ?? Inventory?.FindItemByIdentifier(virtprojID);
            if (proxy?.GetComponent<VirtualizedProjectile>() is not { } projectile) { return false; }
            var ammo = TopIdentifier;
            projectile.ParseProjectileData(ammo);
            proxy.tags = ammo.IsEmpty ? [] : ElementHelper.GetItemPrefab(ammo)?.Tags?.ToHashSet() ?? [];
            return true;
        }

        partial void SyncAmmoState(bool topPop);


        public override void OnItemLoaded()
        {
#if SERVER
            SyncAmmoState(false);
#endif
            VirtualizedTags.Add(item, VirtualizedTags.Magazine);
            Inventory.AllowSwappingContainedItems = AllowSwappingContainedItems;
            containableItemIdentifiers = slotRestrictions.SelectMany(s => s.ContainableItems?.SelectMany(ri => ri.Identifiers) ?? Enumerable.Empty<Identifier>()).ToImmutableHashSet();
            hasSignalConnections = false;
            if (item.Submarine == null || !item.Submarine.Loading)
            {
                SpawnAlwaysContainedItems();
            }
        }

        public override void OnMapLoaded()
        {
            if (itemIds != null)
            {
                initializingLoadedItems = true;
                for (ushort i = 0; i < itemIds.Length; i++)
                {
                    if (i >= Inventory.Capacity)
                    {
                        //legacy support: before item stacking was implemented, revolver for example had a separate slot for each bullet
                        //now there's just one, try to put the extra items where they fit (= stack them)
                        foreach (ushort id in itemIds[i])
                        {
                            if (Entity.FindEntityByID(id) is Item extra && extra.Prefab.Identifier == virtprojID)
                            {
                                Inventory.TryPutItem(extra, user: null, createNetworkEvent: false);
                            }
                        }
                        continue;
                    }
                    foreach (ushort id in itemIds[i])
                    {
                        if (Entity.FindEntityByID(id) is not Item item) { continue; }
                        Inventory.TryPutItem(item, i, false, false, null, createNetworkEvent: false, ignoreCondition: true);
                    }
                }
                initializingLoadedItems = false;
                itemIds = null;
            }

            //outpost and ruins are loaded in multiple stages (each module is loaded separately)
            //spawning items at this point during the generation will cause ID overlaps with the entities in the modules loaded afterwards
            //so let's not spawn them at this point, but in the 1st Update()
            if (item.Submarine?.Info != null && (item.Submarine.Info.IsOutpost || item.Submarine.Info.IsRuin))
            {
                if (SpawnWithId.Length > 0)
                {
                    IsActive = true;
                }
            }
            else
            {
                SpawnAlwaysContainedItems();
            }

            SetContainedItemPositions();
            UpdateAmmoData();
        }

        private void OnContainedSpawn(Item i)
        {
            AlwaysContainedItemsSpawned = true;
            UpdateAmmoData(i);
        }

        private void SpawnAlwaysContainedItems()
        {
            if (AlwaysContainedItemsSpawned || GameMain.NetworkMember is { IsClient: true }) { return; }
            if (Inventory?.FindItemByIdentifier(virtprojID) is { } existing)
            {
                OnContainedSpawn(existing);
                return;
            }
            ItemPrefab.Prefabs.TryGet(virtprojID, out var prefab);
            if (prefab != null && Inventory != null && Inventory.CanProbablyBePut(prefab))
            {
                bool isEditor = false;
#if CLIENT
                isEditor = Screen.Selected == GameMain.SubEditorScreen;
#endif
                if (!isEditor && (Entity.Spawner == null || Entity.Spawner.Removed) && GameMain.NetworkMember == null)
                {
                    var spawnedItem = new Item(prefab, Vector2.Zero, null);
                    OnContainedSpawn(spawnedItem);
                    Inventory.TryPutItem(spawnedItem, null, spawnedItem.AllowedSlots, createNetworkEvent: false);
                }
                else
                {
                    IsActive = true;
                    if (Entity.Spawner is not { Removed: false } spawner) { return; }
                    AlwaysContainedItemsSpawned = true;
                    spawner.AddItemToSpawnQueue(prefab, Inventory, spawnIfInventoryFull: false, onSpawned: OnContainedSpawn);
                }
            }
        }

        private RoundTransfer? transfer;

        public override bool Combine(Item item, Character user)
        {
            var other = item.GetComponent<VirtualizedMagazine>();
            if (other == null && item.GetComponent<VirtualizedAmmoStorage>() == null)
            {
                return base.Combine(item, user);
            }
            // The original receiver owns the timer. A reverse drag only cancels that exact pair,
            // even before the first round when the new source may still be empty.
            if (other?.transfer?.Matches(Item, item) == true)
            {
                other.transfer = null;
                return true;
            }
#if CLIENT
            if (other?.pendingTransferRequest is { } request && request.SourceId == Item.ID &&
                Timing.TotalTime < request.ExpiresAt)
            {
                other.pendingTransferRequest = null;
                return true;
            }
#endif
            if (transfer != null) { return transfer.Matches(item, Item); }
            var next = RoundTransfer.CreateManual(item, this, user);
            if (next == null) { return false; }
            // Returning true on the client sends vanilla's Combine event. Only the authority changes inventory.
            if (GameMain.NetworkMember is not { IsClient: true })
            {
                IsActive = true;
                transfer = next;
            }
#if CLIENT
            else if (other != null)
            {
                // Allow the reverse Combine event while waiting for the first authoritative round.
                // Expire the hint if the server rejects the request without sending an ammo update.
                pendingTransferRequest = (item.ID, Timing.TotalTime + TransferTimePerRound + 1);
            }
#endif
            return true;
        }
    }
}

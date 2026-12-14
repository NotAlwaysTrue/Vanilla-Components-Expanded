using Barotrauma;
using Barotrauma.Items.Components;
using Barotrauma.Plugins;
using System.Collections.Generic;

namespace VCE_VirtualizedMagazine
{
    public class VirtualizedMagazineFactory : ItemComponent
    {
        static IDebugConsole DebugConsole => VanillaComponentsExpanded.VCEPlugin.DebugConsole;

        // 1st. MagazineId 2st. MagazinePrefabId
        public List<(ItemPrefab, MagazinePrefab)> MagazineData
        {
            get;
        }

        public bool SpawnImmediately
        {
            get;
        }

        public bool RemoveAfterSpawn
        {
            get;
        }

        private bool spawned = false;

        public VirtualizedMagazineFactory(Item item, ContentXElement element) : base(item, element)
        {
            SpawnImmediately = element.GetAttributeBool("SpawnImmediately", true);
            RemoveAfterSpawn = element.GetAttributeBool("RemoveAfterSpawn", true);

            IsActive = SpawnImmediately && GameMain.NetworkMember is not { IsClient: true };

            MagazineData = new();

            foreach (var subElement in element.Elements())
            {
                switch (subElement.Name.ToString().ToLowerInvariant())
                {
                    case "magazinedata":
                        var magid = subElement.GetAttributeIdentifier("MagazineID", Identifier.Empty);
                        var magprefabid = subElement.GetAttributeIdentifier("MagazinePrefabID", Identifier.Empty);

                        if (magid.IsEmpty || magprefabid.IsEmpty)
                        {
                            DebugConsole.AddWarning($"Warning: Invalid MagazineData for MagazineFactory {Item.Prefab.Identifier}");
                            continue;
                        }

                        if (!(ItemPrefab.Prefabs.TryGet(magid, out var itemprefab)
                            && itemprefab.ConfigElement.GetChildElement(nameof(VirtualizedMagazine)) != null
                            && MagazinePrefab.Prefabs.TryGet(magprefabid, out var magazineprefab)))
                        {
                            DebugConsole.AddWarning($"Warning: Invalid PrefabIdentifier for MagazineFactory {Item.Prefab.Identifier}");
                            continue;
                        }

                        var amount = subElement.GetAttributeInt("Amount", 1);

                        for (int i = 0; i < amount; i++)
                        {
                            MagazineData.Add((itemprefab, magazineprefab));
                        }

                        continue;
                }
            }
        }

        public override void Update(float deltaTime, Camera cam)
        {
            if (SpawnImmediately && !spawned) { Manufacture(); }
            IsActive = !spawned && SpawnImmediately;
        }

        public override bool Use(float deltaTime, Character? character = null)
        {
            if (spawned && RemoveAfterSpawn) { return false; }
            Manufacture();
            return spawned;
        }

        public void Manufacture()
        {
            if (GameMain.NetworkMember is { IsClient: true } || (spawned && RemoveAfterSpawn) ||
                MagazineData.Count == 0 || Item.Removed || Item.IsInRemoveQueue) { return; }
            var spawner = Entity.Spawner;
            if (spawner is not { Removed: false } && GameMain.NetworkMember != null) { return; }

            spawned = true;
            foreach (var (itemPrefab, preset) in MagazineData)
            {
                if (spawner is not { Removed: false })
                {
                    var result = new Item(itemPrefab, Item.Position, Item.Submarine);
                    LoadAmmoForItem(result, preset);
                    Item.ParentInventory?.TryPutItem(result, null, result.AllowedSlots, createNetworkEvent: false);
                }
                else if (Item.ParentInventory is { } inventory)
                {
                    spawner.AddItemToSpawnQueue(itemPrefab, inventory, spawnIfInventoryFull: true,
                        onSpawned: result => LoadAmmoForItem(result, preset));
                }
                else
                {
                    spawner.AddItemToSpawnQueue(itemPrefab, Item.WorldPosition,
                        onSpawned: result => LoadAmmoForItem(result, preset));
                }
            }
            if (!RemoveAfterSpawn) { return; }
            if (spawner is { Removed: false }) { spawner.AddItemToRemoveQueue(Item); }
            else { Item.Remove(); }
        }

        private static void LoadAmmoForItem(Item item, MagazinePrefab prefab)
        {
            if (item.GetComponent<VirtualizedMagazine>() is { } vm)
            {
                vm.LoadedAmmoIdentifiersArray = prefab.CreateAmmoArray(vm.MaxSize);
            }
        }
    }
}

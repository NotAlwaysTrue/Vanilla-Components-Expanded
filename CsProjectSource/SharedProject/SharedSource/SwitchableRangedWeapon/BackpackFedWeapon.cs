using Barotrauma;
using Barotrauma.Items.Components;
using VCE_VirtualizedMagazine;

namespace VCE_SRW
{
    public partial class BackpackFedWeapon : SwitchableRangedWeapon
    {
        private readonly List<Identifier> allowedBackPackTags = [];
        private readonly List<Identifier> allowedProjectileTags;
        private readonly List<int> allowedSelfContainerIndex = [];
        private int currentslotindex;

        [InGameEditable, Serialize(0, IsPropertySaveable.Yes, alwaysUseInstanceValues: true)]
        public int CurrentSlotIndex
        {
            get
            {
                if (currentslotindex >= allowedSelfContainerIndex.Count && currentslotindex >= SlotCount)
                {
                    currentslotindex = 0;
                }
                return currentslotindex;
            }
            set
            {
                currentslotindex = value >= 0 && value < SlotCount ? value : 0;
            }
        }

        [InGameEditable, Serialize(true, IsPropertySaveable.Yes, alwaysUseInstanceValues: true)]
        public bool UseAllBackpackAvailable { get; set; }

        [InGameEditable, Serialize(true, IsPropertySaveable.Yes, alwaysUseInstanceValues: true)]
        public bool TriggerOnUseOnContainer { get; set; }

        public BackpackFedWeapon(Item item, ContentXElement element) : base(item, element)
        {
            allowedBackPackTags = element.GetAttributeIdentifierArray(nameof(allowedBackPackTags), Array.Empty<Identifier>()).ToList();
            allowedProjectileTags = element.GetAttributeIdentifierArray(nameof(allowedProjectileTags), Array.Empty<Identifier>()).ToList();
            allowedSelfContainerIndex = element.GetAttributeIntArray(nameof(allowedSelfContainerIndex), Array.Empty<int>()).ToList();
            UseAllBackpackAvailable = element.GetAttributeBool(nameof(UseAllBackpackAvailable), true);
            TriggerOnUseOnContainer = element.GetAttributeBool(nameof(TriggerOnUseOnContainer), true);
            CurrentSlotIndex = element.GetAttributeInt(nameof(CurrentSlotIndex), 0);
        }

        protected override Projectile? SelectProjectile(ref Item? onUseTarget, bool triggerOnUseOnContainers) =>
            FindProjectile(ref onUseTarget, triggerOnUseOnContainers && TriggerOnUseOnContainer);

        internal int SlotCount => allowedSelfContainerIndex.Count +
            (GetBackpackInventory() is { } backpack ? (UseAllBackpackAvailable ? 1 : backpack.Capacity) : 0);

        private ItemInventory? GetBackpackInventory()
        {
            Item? backpack = (item.ParentInventory as CharacterInventory)?.GetItemInLimbSlot(InvSlotType.Bag);
            return allowedBackPackTags.Count > 0 && backpack?.HasTag(allowedBackPackTags) == true ? backpack.OwnInventory : null;
        }

        public Projectile? FindProjectile(ref Item? projectileContainer, bool triggerOnUseOnContainers = false)
        {
            projectileContainer = null;
            int backpackSlot = CurrentSlotIndex - allowedSelfContainerIndex.Count;
            if (backpackSlot < 0)
            {
                return FindSlotProjectile(item.OwnInventory, allowedSelfContainerIndex[CurrentSlotIndex],
                    ref projectileContainer, triggerOnUseOnContainers);
            }

            ItemInventory? backpack = GetBackpackInventory();
            if (!UseAllBackpackAvailable)
            {
                return FindSlotProjectile(backpack, backpackSlot, ref projectileContainer, triggerOnUseOnContainers);
            }

            Projectile? projectile = backpack?.FindItem(IsUsableContainedProjectile, recursive: true)?.GetComponent<Projectile>();
            if (triggerOnUseOnContainers && projectile?.Item.ParentInventory?.Owner is Item container)
            {
                projectileContainer = container.GetComponent<ItemContainer>()?.Item;
            }
            return projectile;
        }

        private Projectile? FindSlotProjectile(ItemInventory? inventory, int slotIndex, ref Item? projectileContainer,
            bool triggerOnUseOnContainers)
        {
            if (inventory == null || slotIndex < 0 || slotIndex >= inventory.Capacity) { return null; }

            foreach (Item slotItem in inventory.GetItemsAt(slotIndex))
            {
                if (IsUsableProjectile(slotItem, requireContainer: false)) { return slotItem.GetComponent<Projectile>(); }

                Projectile? projectile = slotItem.OwnInventory?.FindItem(IsUsableContainedProjectile, recursive: true)?.GetComponent<Projectile>();
                if (projectile == null) { continue; }

                Item container = projectile.Item.Container ?? slotItem;
                if (triggerOnUseOnContainers)
                {
                    projectileContainer = container.GetComponent<ItemContainer>()?.Item;
                }
                return projectile;
            }

            return null;
        }

        private bool IsUsableContainedProjectile(Item projectileItem) => IsUsableProjectile(projectileItem, requireContainer: true);

        private bool IsUsableProjectile(Item projectileItem, bool requireContainer)
        {
            if (projectileItem.body == null || projectileItem.GetComponent<Projectile>() is not { } projectile) { return false; }

            if (projectile is VirtualizedProjectile)
            {
                VirtualizedMagazine? magazine = GetVirtualizedMagazine(projectile);
                if (magazine == null || (checkMagCondition && (projectileItem.Condition <= 0 || magazine.Item.Condition <= 0))) { return false; }

                Identifier ammo = magazine.TopIdentifier;
                return !ammo.IsEmpty && ProjectilePrefab.Find(ammo) != ProjectilePrefab.Empty &&
                    (allowedProjectileTags.Count == 0 || ItemPrefab.FindByIdentifier(ammo) is ItemPrefab prefab &&
                        VirtualizedMagazine.PrefabHasTag(prefab, allowedProjectileTags));
            }

            Item? container = projectileItem.Container;
            if (requireContainer && (container == null || checkMagCondition && container.Condition <= 0)) { return false; }
            if (checkMagCondition && projectileItem.Condition <= 0) { return false; }
            return allowedProjectileTags.Count == 0 || projectileItem.HasTag(allowedProjectileTags);
        }
    }
}

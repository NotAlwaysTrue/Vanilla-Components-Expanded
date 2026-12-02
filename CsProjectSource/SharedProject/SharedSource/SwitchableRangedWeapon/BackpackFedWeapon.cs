using Barotrauma;
using Barotrauma.Items.Components;
using Barotrauma.Networking;
using Microsoft.Xna.Framework;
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
                return currentslotindex;
            }
            set
            {
                ItemInventory? backpack = GetBackpackInventory();
                int backpackSlots = backpack == null ? 0 : UseAllBackpackAvailable ? 1 : backpack.Capacity;
                int slotCount = allowedSelfContainerIndex.Count + backpackSlots;
                currentslotindex = value >= 0 && value < slotCount ? value : 0;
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
            CurrentSlotIndex = 0;
        }

        public override bool Use(float deltaTime, Character? character = null)
        {
            bool shouldbotshoot = ShouldBotShoot(deltaTime, character);
            switch (switchableFiremodes[currentFireModeSelected])
            {
                case FireMode.Safe:
                    return false;
                case FireMode.Semi:
                    if (roundsshot >= 1 || !shouldbotshoot)
                    {
                        return false;
                    }
                    break;
                case FireMode.Burst:
                    if (roundsshot >= shotsPerBurst || !shouldbotshoot)
                    {
                        return false;
                    }
                    break;
            }
            tryingToCharge = true;
            if (character == null || character.Removed) { return false; }
            if ((item.RequireAimToUse && !character.IsKeyDown(InputType.Aim)) || ReloadTimer > 0.0f) { return false; }
            if (CurrentChargeTime < MaxChargeTime) { return false; }

            IsActive = true;

            float baseReloadTime;
            if (switchableFiremodes[currentFireModeSelected] == FireMode.Burst)
            {
                baseReloadTime = burstReload;
            }
            else
            {
                baseReloadTime = reload;
            }
            float weaponSkill = character.GetSkillLevel(Tags.WeaponsSkill);

            bool applyReloadFailure = ReloadSkillRequirement > 0 && ReloadNoSkill > reload && weaponSkill < ReloadSkillRequirement;
            if (applyReloadFailure)
            {
                //Examples, assuming 40 weapon skill required: 1 - 40/40 = 0 ... 1 - 0/40 = 1 ... 1 - 20 / 40 = 0.5
                float reloadFailure = MathHelper.Clamp(1 - (weaponSkill / ReloadSkillRequirement), 0, 1);
                baseReloadTime = MathHelper.Lerp(reload, ReloadNoSkill, reloadFailure);
            }

            if (character.IsDualWieldingRangedWeapons())
            {
                baseReloadTime *= Math.Max(1f, ApplyDualWieldPenaltyReduction(character, DualWieldReloadTimePenaltyMultiplier, neutralValue: 1f));
            }

            ReloadTimer = baseReloadTime / (1 + character?.GetStatValue(StatTypes.RangedAttackSpeed) ?? 0f);
            ReloadTimer /= 1f + item.GetQualityModifier(Quality.StatType.FiringRateMultiplier);

            CurrentChargeTime = 0f;

            var abilityRangedWeapon = new AbilityRangedWeapon(item);
            character.CheckTalents(AbilityEffectType.OnUseRangedWeapon, abilityRangedWeapon);

            if (item.AiTarget != null)
            {
                item.AiTarget.SoundRange = item.AiTarget.MaxSoundRange;
                item.AiTarget.SightRange = item.AiTarget.MaxSightRange;
            }

            float degreeOfFailure = 1.0f - DegreeOfSuccess(character);
            degreeOfFailure *= degreeOfFailure;
            if (degreeOfFailure > Rand.Range(0.0f, 1.0f))
            {
                ApplyStatusEffects(ActionType.OnFailure, 1.0f, character);
            }
            for (int i = 0; i < ProjectileCount; i++)
            {
                Item? onUseTarget = null;
                Projectile? projectile = FindProjectile(ref onUseTarget, TriggerOnUseOnContainer);
                if (projectile == null)
                {
                    if (i == 0)
                    {
                        LastProjectile = null;
                        return false;
                    }
                    break;
                }

                VirtualizedMagazine? magazine = GetVirtualizedMagazine(projectile);
                if (magazine != null && projectile is VirtualizedProjectile virtualProjectile)
                {
                    virtualProjectile.EnsureProjectileData(magazine.TopIdentifier);
                }

                projectile.Spread += ProjectileSpreadModifier;
                Vector2 barrelPos = TransformedBarrelPos + item.body.SimPosition;
                float rotation = (Item.body.Dir == 1.0f) ? Item.body.Rotation : Item.body.Rotation - MathHelper.Pi;
                float spread = GetSpread(character) * projectile.GetSpreadFromPool();

                var lastProjectile = LastProjectile;
                if (lastProjectile != projectile)
                {
                    //Note that we always snap the rope here, unlike when firing a rope from a turret.
                    //That's because handheld RangedWeapons have some special logic for handling the rope,
                    //which doesn't support multiple attached ropes (see Holdable.GetRope and the references to it)
                    lastProjectile?.Item.GetComponent<Rope>()?.Snap();
                }

                float rangedAttackMultiplier = character?.GetStatValue(StatTypes.RangedAttackMultiplier) ?? 0;
                float damageMultiplier = (1f + item.GetQualityModifier(Quality.StatType.FirepowerMultiplier) + rangedAttackMultiplier) * WeaponDamageModifier;
                projectile.Launcher = item;
                ignoredBodies.Clear();
                if (!projectile.DamageUser)
                {
                    foreach (Limb l in character.AnimController.Limbs)
                    {
                        if (l.IsSevered) { continue; }
                        ignoredBodies.Add(l.body.FarseerBody);
#if SERVER
                        ignoredBodies.Add(l.LagCompensatedBody.FarseerBody);
#endif
                    }

                    foreach (Item heldItem in character.HeldItems)
                    {
                        var holdable = heldItem.GetComponent<Holdable>();
                        if (holdable?.Pusher != null)
                        {
                            ignoredBodies.Add(holdable.Pusher.FarseerBody);
                        }
                    }
                }
                projectile.Item.body.Dir = Item.body.Dir;
                projectile.Shoot(character, character.AnimController.AimSourceSimPos, barrelPos, rotation + spread, ignoredBodies: ignoredBodies.ToList(), createNetworkEvent: false, damageMultiplier, LaunchImpulse);
                if (magazine != null)
                {
                    if (i == 0) { ApplyRecoil(rotation + spread); }
                    magazine.Use(deltaTime, character);
                }
                else
                {
                    projectile.Item.GetComponent<Rope>()?.Attach(Item, projectile.Item);
                    if (projectile.Item.body != null)
                    {
                        if (i == 0) { ApplyRecoil(projectile.Item.body.Rotation); }
                        projectile.Item.body.ApplyTorque(projectile.Item.body.Mass * degreeOfFailure * 20.0f * projectile.GetSpreadFromPool());
                    }
                    Item.RemoveContained(projectile.Item);
                }
                onUseTarget?.ApplyStatusEffects(ActionType.OnUse, 1.0f);
                LastProjectile = projectile;
            }

            LaunchProjSpecific();

            //TODO: Add random time multiplier for Bots
            BotReloadTimer = (BotReload / (1 + character?.GetStatValue(StatTypes.RangedAttackSpeed) ?? 0));
            triggerReleased = false;
            roundsshot += 1;

            return true;
        }

        partial void LaunchProjSpecific();

        private void ApplyRecoil(float rotation)
        {
            Vector2 direction = new(MathF.Cos(rotation), MathF.Sin(rotation));
            Item.body.ApplyLinearImpulse(direction * Item.body.Mass * -50.0f, maxVelocity: NetConfig.MaxPhysicsBodyVelocity);
        }

        private ItemInventory? GetBackpackInventory()
        {
            Item? backpack = (item.ParentInventory as CharacterInventory)?.GetItemInLimbSlot(InvSlotType.Bag);
            return backpack?.HasTag(allowedBackPackTags) == true ? backpack.OwnInventory : null;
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
            if (inventory == null) { return null; }

            foreach (Item slotItem in inventory.GetItemsAt(slotIndex))
            {
                if (IsUsableProjectile(slotItem, requireContainer: false)) { return slotItem.GetComponent<Projectile>(); }

                Projectile? projectile = slotItem.OwnInventory?.FindItem(IsUsableContainedProjectile, recursive: true)?.GetComponent<Projectile>();
                if (projectile == null) { continue; }

                Item container = GetVirtualizedMagazine(projectile)?.Item ?? slotItem;
                if (triggerOnUseOnContainers && container.Condition > 0.0f)
                {
                    projectileContainer = container.GetComponent<ItemContainer>()?.Item;
                }
                return projectile;
            }

            return null;
        }

        private static VirtualizedMagazine? GetVirtualizedMagazine(Projectile projectile) =>
            projectile is VirtualizedProjectile && projectile.Item.ParentInventory?.Owner is Item owner &&
            owner.GetComponent<VirtualizedMagazine>() is { } magazine && projectile.Item.ParentInventory == magazine.Inventory
                ? magazine : null;

        private bool IsUsableContainedProjectile(Item projectileItem) => IsUsableProjectile(projectileItem, requireContainer: true);

        private bool IsUsableProjectile(Item projectileItem, bool requireContainer)
        {
            if (projectileItem.GetComponent<Projectile>() is not { } projectile) { return false; }

            if (projectile is VirtualizedProjectile)
            {
                VirtualizedMagazine? magazine = GetVirtualizedMagazine(projectile);
                if (magazine == null || projectileItem.body == null || (checkMagCondition && magazine.Item.Condition <= 0)) { return false; }

                Identifier ammo = magazine.TopIdentifier;
                return !ammo.IsEmpty && ProjectilePrefab.Find(ammo) != ProjectilePrefab.Empty &&
                    (allowedProjectileTags.Count == 0 || ItemPrefab.FindByIdentifier(ammo) is ItemPrefab prefab &&
                        VirtualizedMagazine.PrefabHasTag(prefab, allowedProjectileTags));
            }

            Item? container = projectileItem.Container;
            if (requireContainer && (container == null || projectileItem.Condition <= 0 || checkMagCondition && container.Condition <= 0)) { return false; }
            if (checkMagCondition && projectileItem.Condition <= 0) { return false; }
            return allowedProjectileTags.Count == 0 || projectileItem.HasTag(allowedProjectileTags);
        }
    }
}

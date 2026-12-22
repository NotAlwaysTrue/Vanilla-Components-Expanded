using Barotrauma.Items.Components;
using Barotrauma.Networking;
using VCE_VirtualizedMagazine;

namespace VCE_SRW
{
    public partial class SwitchableRangedWeapon : RangedWeapon
    {
        // Subscribers can observe a shot without detouring methods in a collectible assembly.
        // Only set cancel to true. AfterUse also runs for cancelled and failed attempts.
        public delegate void UseHandler(SwitchableRangedWeapon weapon, Character? user, ref bool cancel);
        public delegate void RemovalHandler(Item weapon, Item projectile, ref bool keep);
        public static event UseHandler? BeforeUse;
        public static event Action<SwitchableRangedWeapon, float, Character?, bool>? AfterUse;
        public static event Action<SwitchableRangedWeapon, Projectile>? ProjectileSelected;
        public static event RemovalHandler? RemovingProjectile;

        public float BotReloadTimer { get; protected set; }

        private int currentselected = 0;
        public int CurrentSelected
        {
            get { return currentselected; }
            set { currentProjectileSelected = value; }
        }

        private int currentfiremode = 0;

        private int maxselectable = 1;

        protected int maxfiremodeselectable = 1;

        protected int roundsshot = 0;

        private float burstreload;

        private float botreload;

        private bool triggerreleased = true;

        private bool domagcheck = true;

        private float projectilespreadmodifier = 0;

        protected List<Identifier> switchableProjectiles;

        protected List<int> switchableSlots;

        protected List<FireMode> switchableFiremodes;

        [InGameEditable, Serialize(0, IsPropertySaveable.Yes, alwaysUseInstanceValues: true)]
        public int currentFireModeSelected
        {
            get { return currentfiremode; }
            set { currentfiremode = (value <= (maxfiremodeselectable - 1) && value >= 0) ? value : 0; }
        }

        [InGameEditable, Serialize(0.0f, IsPropertySaveable.No, alwaysUseInstanceValues: true)]
        public float ProjectileSpreadModifier
        {
            get { return projectilespreadmodifier; }
            set { projectilespreadmodifier = value; }
        }

        [InGameEditable, Serialize(0, IsPropertySaveable.Yes, alwaysUseInstanceValues: true)]
        public int currentProjectileSelected
        {
            get { return currentselected; }
            set { currentselected = (value >= 0 && value < maxselectable) ? value : 0; }
        }

        [Serialize(true, IsPropertySaveable.Yes, alwaysUseInstanceValues: true)]
        public bool checkMagCondition
        {
            get
            {
                return domagcheck;
            }
            set
            {
                domagcheck = value;
            }
        }

        [InGameEditable, Serialize(true, IsPropertySaveable.Yes, alwaysUseInstanceValues: true)]
        public bool triggerReleased
        {
            get
            {
                return triggerreleased;
            }
            set
            {
                if (value)
                {
                    roundsshot = 0;
                }
                triggerreleased = value;
            }
        }


        [Editable, Serialize(0, IsPropertySaveable.Yes, alwaysUseInstanceValues: true)]
        public int shotsPerBurst
        {
            get;
            set;
        }

        [Editable, Serialize(0.0f, IsPropertySaveable.Yes, alwaysUseInstanceValues: true)]
        public float burstReload
        {
            get { return burstreload; }
            set { burstreload = Math.Max(value, 0.0f); }
        }

        [Editable, Serialize(0.1f, IsPropertySaveable.Yes, alwaysUseInstanceValues: true)]
        public float BotReload
        {
            get { return botreload; }
            set { botreload = Math.Max(value, 0.0f); }
        }


        public SwitchableRangedWeapon(Item item, ContentXElement element)
            : base(item, element)
        {
            // The equipped HUD also drives mode switching and trigger release.
            DrawHudWhenEquipped = element.GetAttributeBool(nameof(DrawHudWhenEquipped), true);
            switchableProjectiles = element.GetAttributeIdentifierArray(nameof(switchableProjectiles), Array.Empty<Identifier>()).ToList();
            switchableSlots = element.GetAttributeIntArray(nameof(switchableSlots), Array.Empty<int>()).ToList();
            List<string> switchableFiremodesStr = element.GetAttributeStringArray(nameof(switchableFiremodes), Array.Empty<string>()).ToList();
            switchableFiremodes = WriteFiremode(switchableFiremodesStr);
            if (switchableSlots.Count != 0)
            {
                maxselectable = switchableSlots.Count;
            }
            else if (switchableProjectiles.Count != 0)
            {
                maxselectable = switchableProjectiles.Count;
            }
            else
            {
                maxselectable = 1;
            }
            maxfiremodeselectable = switchableFiremodes.Count;
            currentFireModeSelected = element.GetAttributeInt(nameof(currentFireModeSelected), 0);
            currentProjectileSelected = element.GetAttributeInt(nameof(currentProjectileSelected), 0);
            BotReload = element.GetAttributeFloat(nameof(botreload), MathHelper.Lerp(reload, reload * 4, 1 - reload));
        }

        private List<FireMode> WriteFiremode(List<string> FireModeStr)
        {
            if (FireModeStr.Count == 0)
            {
                return [FireMode.Auto];
            }
            List<FireMode> TempFireMode = new List<FireMode>();
            foreach (string FM in FireModeStr)
            {
                bool success = Enum.TryParse(FM, true, out FireMode fireMode);
                if (success && Enum.IsDefined(fireMode))
                {
                    TempFireMode.Add(fireMode);
                }
                else
                {
                    DebugConsole.AddWarning($"Invalid FireMode {FM} found in {this.item.Name}");
                }
            }
            return TempFireMode.Count == 0 ? [FireMode.Auto] : TempFireMode;
        }

        public override bool Use(float deltaTime, Character? character = null)
        {
            bool cancel = false, fired = false;
            try
            {
                BeforeUse?.Invoke(this, character, ref cancel);
                fired = !cancel && TryFire(deltaTime, character);
                return fired;
            }
            finally { AfterUse?.Invoke(this, deltaTime, character, fired); }
        }

        private bool TryFire(float deltaTime, Character? character)
        {
            bool shouldbotshoot = ShouldBotShoot(deltaTime, character);
            switch (switchableFiremodes[currentfiremode])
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
            if (FindProjectile() == null) { LastProjectile = null; return false; }

            IsActive = true;

            float baseReloadTime;
            if (switchableFiremodes[currentfiremode] == FireMode.Burst)
            {
                baseReloadTime = burstreload;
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
                baseReloadTime = MathHelper.Lerp(baseReloadTime, ReloadNoSkill, reloadFailure);
            }

            if (character.IsDualWieldingRangedWeapons())
            {
                baseReloadTime *= Math.Max(1f, ApplyDualWieldPenaltyReduction(character, DualWieldReloadTimePenaltyMultiplier, neutralValue: 1f));
            }

            ReloadTimer = baseReloadTime / (1 + character.GetStatValue(StatTypes.RangedAttackSpeed));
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
                Projectile? projectile = SelectProjectile(ref onUseTarget, true);
                if (projectile == null)
                {
                    if (i == 0)
                    {
                        LastProjectile = null;
                        return false;
                    }
                    break;
                }

                ProjectileSelected?.Invoke(this, projectile);
                VirtualizedMagazine? magazine = GetVirtualizedMagazine(projectile);
                if (magazine != null && projectile is VirtualizedProjectile virtualProjectile)
                {
                    virtualProjectile.EnsureProjectileData(magazine.TopIdentifier);
                }

                float originalSpread = projectile.Spread;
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

                float rangedAttackMultiplier = character.GetStatValue(StatTypes.RangedAttackMultiplier);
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
                try
                {
                    projectile.Spread = originalSpread + ProjectileSpreadModifier;
                    ProjectileShootDispatcher.DispatchShoot(projectile, character, character.AnimController.AimSourceSimPos,
                        barrelPos, rotation + spread, ignoredBodies.ToList(), false, damageMultiplier, LaunchImpulse);
                }
                finally
                {
                    projectile.Spread = originalSpread;
                }
                if (magazine != null)
                {
                    if (i == 0) { ApplyRecoil(rotation + spread); }
                    if (this is BackpackFedWeapon) { magazine.Use(deltaTime, character); }
                }
                else
                {
                    projectile.Item.GetComponent<Rope>()?.Attach(Item, projectile.Item);
                    if (projectile.Item.body != null)
                    {
                        if (i == 0) { ApplyRecoil(projectile.Item.body.Rotation); }
                        projectile.Item.body.ApplyTorque(projectile.Item.body.Mass * degreeOfFailure * 20.0f * projectile.GetSpreadFromPool());
                    }
                    bool keep = false;
                    RemovingProjectile?.Invoke(Item, projectile.Item, ref keep);
                    if (!keep) { Item.RemoveContained(projectile.Item); }
                }
                onUseTarget?.ApplyStatusEffects(ActionType.OnUse, 1.0f);
                LastProjectile = projectile;
            }

            LaunchProjSpecific();

            BotReloadTimer = BotReload / (1 + character.GetStatValue(StatTypes.RangedAttackSpeed));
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

        public new Projectile? FindProjectile(bool triggerOnUseOnContainers = false)
        {
            Item? container = null;
            return SelectProjectile(ref container, triggerOnUseOnContainers);
        }

        protected virtual Projectile? SelectProjectile(ref Item? onUseTarget, bool triggerOnUseOnContainers)
        {
            if (item.OwnInventory is not { } inventory) { return null; }
            bool Usable(Item round)
            {
                if (round.GetComponent<Projectile>() is not { } projectile || round.body == null) { return false; }
                if (checkMagCondition && (round.Condition <= 0 || round.Container is { Condition: <= 0 })) { return false; }
                if (projectile is VirtualizedProjectile vp)
                {
                    if (GetVirtualizedMagazine(vp) is not { LoadedCount: > 0 } magazine) { return false; }
                    vp.EnsureProjectileData(magazine.TopIdentifier);
                }
                return true;
            }

            if (switchableSlots.Count == 0 && switchableProjectiles.Count > 0)
            {
                Identifier id = switchableProjectiles[currentselected];
                return inventory.FindItem(round => Usable(round) && (round.HasTag(id) ||
                    round.Prefab.Identifier == id || GetVirtualizedMagazine(round.GetComponent<Projectile>())?.TopIdentifier == id),
                    recursive: true)?.GetComponent<Projectile>();
            }

            int slot = switchableSlots.Count == 0 ? 0 : switchableSlots[currentselected];
            if (slot < 0 || slot >= inventory.Capacity) { return null; }
            foreach (var source in inventory.GetItemsAt(slot))
            {
                if (Usable(source)) { return source.GetComponent<Projectile>(); }
                if (source.OwnInventory?.FindItem(Usable, recursive: false) is { } round)
                {
                    return round.GetComponent<Projectile>();
                }
            }
            return null;
        }

        protected static VirtualizedMagazine? GetVirtualizedMagazine(Projectile projectile) =>
            (projectile as VirtualizedProjectile)?.Magazine;

        public bool ShouldBotShoot(float deltaTime, Character? character)
        {
            BotReloadTimer -= deltaTime;

            if (character == null) { return false; }
            if (!character.IsBot) { return true; }

            if (BotReloadTimer <= 0)
            {
                BotReloadTimer = 0;
                triggerReleased = true;
                return true;
            }
            return false;
        }
    }
}

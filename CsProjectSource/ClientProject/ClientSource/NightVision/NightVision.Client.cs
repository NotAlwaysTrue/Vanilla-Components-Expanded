using VanillaComponentsExpanded;

namespace VCE_NightVision;

public sealed partial class NightVision
{
    private enum ToggleMode { Off, NightOnly, NightAndThermal }

    private static ToggleMode mode = ToggleMode.NightAndThermal;
    private static ulong lastEquipOrder;
    private static readonly Dictionary<AfflictionPrefab, NightVisionSettings> afflictionSettings = new();
    private Character? wearer;
    private ulong equipOrder;

    internal static bool ThermalEnabled => mode == ToggleMode.NightAndThermal;

    public override void Equip(Character character)
    {
        if (wearer != character)
        {
            wearer = character;
            equipOrder = ++lastEquipOrder;
        }
        IsActive = true;
    }

    private void ForgetWearer()
    {
        wearer = null;
        IsActive = false;
    }

    public override void Unequip(Character character)
    {
        if (wearer == character) ForgetWearer();
    }
    public override void Drop(Character dropper, bool setTransform = true) => ForgetWearer();
    public override void RemoveComponentSpecific() { ForgetWearer(); base.RemoveComponentSpecific(); }
    public override void ShallowRemoveComponentSpecific() { ForgetWearer(); base.ShallowRemoveComponentSpecific(); }

    [HarmonyPatch(typeof(ContentPackageManager.EnabledPackages), nameof(ContentPackageManager.EnabledPackages.SortContent))]
    private static class AfflictionSettingsPatch
    {
        private static void Postfix()
        {
            afflictionSettings.Clear();
            foreach (var prefab in AfflictionPrefab.Prefabs)
            {
                if (prefab.configElement.GetChildElement("nightvision") is { } element)
                    afflictionSettings[prefab] = NightVisionSettings.FromAffliction(element);
            }
        }
    }

    internal static void UpdateToggle(float deltaTime)
    {
        if (Character.Controlled is not { Removed: false, IsDead: false } user ||
            Screen.Selected != GameMain.GameScreen || GameMain.Instance.Paused || !GameMain.WindowActive || GUI.InputBlockingMenuOpen ||
            DebugConsole.IsOpen || GUI.KeyboardDispatcher.Subscriber != null ||
            VCEPlugin.NightVisionToggleKey?.IsHit() != true) return;

        ToggleFor(user);
    }

    private static void ToggleFor(Character user)
    {
        var source = FindSource(user);
        if (source == null)
        {
            var device = FindEquippedDevice(user, checkRequiredItems: false);
            if (device == null) return;
            if (mode == ToggleMode.Off) device.MeetsItemRequirements(user, addMessage: true);
            else mode = ToggleMode.Off;
            return;
        }

        bool hasThermal = source.Thermal is { Draw: true };
        mode = mode switch
        {
            ToggleMode.Off => hasThermal ? ToggleMode.NightAndThermal : ToggleMode.NightOnly,
            ToggleMode.NightAndThermal when hasThermal => ToggleMode.NightOnly,
            _ => ToggleMode.Off
        };
    }

    internal static NightVisionSettings? ForControlledCharacter() =>
        mode != ToggleMode.Off && Character.Controlled is { Removed: false, IsDead: false } user ? FindSource(user) : null;

    private static NightVisionSettings? FindSource(Character user)
    {
        if (FindEquippedDevice(user) is { } device) return device.Settings;
        if (afflictionSettings.Count == 0 || user.CharacterHealth is not { } health) return null;

        NightVisionSettings? selected = null;
        float strongest = 0f;
        foreach (var affliction in health.afflictions.Keys)
        {
            float strength = affliction.Strength;
            if (strength > strongest && strength >= affliction.Prefab.ActivationThreshold &&
                afflictionSettings.TryGetValue(affliction.Prefab, out var settings))
            {
                selected = settings;
                strongest = strength;
            }
        }
        return selected;
    }

    private static bool IsUsable(Item item) =>
        item is { Condition: > 0, Removed: false, IsDisabled: false, IsInRemoveQueue: false };

    private static NightVision? FindEquippedDevice(Character user, bool checkRequiredItems = true)
    {
        if (user.Inventory is not { } inventory) return null;

        NightVision? selected = null;
        for (int i = 0; i < inventory.Capacity; i++)
        {
            if (inventory.SlotTypes[i] == InvSlotType.Any ||
                inventory.GetItemAt(i) is not { } item || !IsUsable(item)) continue;

            foreach (var component in item.Components)
            {
                if (component is not NightVision { IsActive: true } device || device.wearer != user ||
                    (selected != null && device.equipOrder <= selected.equipOrder)) continue;
                if (checkRequiredItems && !device.MeetsItemRequirements(user, addMessage: false)) continue;

                selected = device;
            }
        }
        return selected ?? FindMountedDevice(user, inventory, checkRequiredItems);
    }

    private static NightVision? FindMountedDevice(Character user, CharacterInventory inventory, bool checkRequiredItems)
    {
        // Only inspect the immediate contents of worn gear. Bags and held containers are storage.
        for (int i = 0; i < inventory.Capacity; i++)
        {
            if (inventory.SlotTypes[i] is not (InvSlotType.Head or InvSlotType.Headset or
                InvSlotType.InnerClothes or InvSlotType.OuterClothes)) continue;
            if (inventory.GetItemAt(i) is not { } host || !IsUsable(host) || host.OwnInventories.IsDefaultOrEmpty) continue;

            foreach (var container in host.OwnInventories)
            {
                if (container.IsEmpty()) continue;
                foreach (var child in container.AllItems)
                {
                    if (!IsUsable(child)) continue;
                    foreach (var component in child.Components)
                    {
                        if (component is not NightVision device) continue;
                        // Mounted devices don't receive Equip. Only require activation for explicit XML conditions.
                        if (device.IsActiveConditionals is { Count: > 0 } && !device.IsActive) continue;
                        if (!checkRequiredItems || device.MeetsItemRequirements(user, addMessage: false)) return device;
                    }
                }
            }
        }
        return null;
    }

    private bool MeetsItemRequirements(Character user, bool addMessage)
    {
        foreach (var group in RequiredItems.Values)
        {
            foreach (var requirement in group)
            {
                if (requirement.IsOptional || requirement.CheckRequirements(user, Item)) continue;
                if (addMessage && !requirement.Msg.IsNullOrEmpty())
                    GUI.AddMessage(requirement.Msg, Microsoft.Xna.Framework.Color.Red);
                return false;
            }
        }
        return true;
    }

    internal static void EndRound(GameSession session) => ResetClientState();

    internal static void ResetClientState()
    {
        mode = ToggleMode.NightAndThermal;
        NightVisionRenderer.Reset();
    }
}

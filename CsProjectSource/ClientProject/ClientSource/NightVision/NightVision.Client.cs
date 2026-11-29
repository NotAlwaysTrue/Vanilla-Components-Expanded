using VanillaComponentsExpanded;

namespace VCE_NightVision;

public sealed partial class NightVision
{
    private enum ToggleMode { Off, NightOnly, NightAndThermal }

    private static ToggleMode mode = ToggleMode.NightAndThermal;
    private static ulong lastEquipOrder;
    private static double lastToggleTime = double.NegativeInfinity;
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

    public override void Update(float deltaTime, Camera cam)
    {
        if (wearer is not { } user || user != Character.Controlled || lastToggleTime == Timing.TotalTime ||
            Screen.Selected != GameMain.GameScreen || !GameMain.WindowActive || GUI.InputBlockingMenuOpen ||
            DebugConsole.IsOpen || GUI.KeyboardDispatcher.Subscriber != null ||
            VCEPlugin.NightVisionToggleKey?.IsHit() != true) return;

        ToggleFor(user);
    }

    private void ToggleFor(Character user)
    {
        var usableDevice = FindEquippedDevice(user);
        if ((usableDevice ?? FindEquippedDevice(user, checkRequiredItems: false)) != this) return;

        lastToggleTime = Timing.TotalTime;
        bool hasThermal = usableDevice?.Thermal is { Draw: true };
        if (mode != ToggleMode.Off)
        {
            mode = ThermalEnabled && hasThermal ? ToggleMode.NightOnly : ToggleMode.Off;
        }
        else if (usableDevice != null)
        {
            mode = hasThermal ? ToggleMode.NightAndThermal : ToggleMode.NightOnly;
        }
        else
        {
            MeetsItemRequirements(user, addMessage: true);
        }
    }

    internal static NightVision? ForControlledCharacter() => mode == ToggleMode.Off ? null : FindEquippedDevice(Character.Controlled);

    private static NightVision? FindEquippedDevice(Character? user, bool checkRequiredItems = true)
    {
        if (user is not { Removed: false, IsDead: false, Inventory: { } inventory }) return null;

        NightVision? selected = null;
        for (int i = 0; i < inventory.Capacity; i++)
        {
            if (inventory.SlotTypes[i] == InvSlotType.Any ||
                inventory.GetItemAt(i) is not { Condition: > 0, Removed: false, IsDisabled: false, IsInRemoveQueue: false } item) continue;

            foreach (var component in item.Components)
            {
                if (component is not NightVision { IsActive: true } device || device.wearer != user ||
                    (selected != null && device.equipOrder <= selected.equipOrder)) continue;
                if (checkRequiredItems && !device.MeetsItemRequirements(user, addMessage: false)) continue;

                selected = device;
            }
        }
        return selected;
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
        lastToggleTime = double.NegativeInfinity;
        NightVisionRenderer.Reset();
    }
}

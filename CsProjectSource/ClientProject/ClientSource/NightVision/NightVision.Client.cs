using VanillaComponentsExpanded;

namespace VCE_NightVision;

public sealed partial class NightVision
{
    private static bool enabled = true;
    private static ulong lastEquipOrder;
    private static double lastToggleTime = double.NegativeInfinity;
    private Character? wearer;
    private ulong equipOrder;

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
            VCEPlugin.NightVisionToggleKey?.IsHit() != true || FindEquippedDevice(user) != this) return;

        lastToggleTime = Timing.TotalTime;
        enabled = !enabled;
    }

    internal static NightVision? ForControlledCharacter() => enabled ? FindEquippedDevice(Character.Controlled) : null;

    private static NightVision? FindEquippedDevice(Character? user)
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

                selected = device;
            }
        }
        return selected;
    }

    internal static void EndRound(GameSession session) => ResetClientState();

    internal static void ResetClientState()
    {
        enabled = true;
        lastToggleTime = double.NegativeInfinity;
        NightVisionRenderer.Reset();
    }
}

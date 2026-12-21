global using Barotrauma;
global using HarmonyLib;
global using Microsoft.Xna.Framework;
using Barotrauma.Plugins;
using System.Runtime.CompilerServices;
using VCE_APS;
using VCE_Smoke;
using VCE_ArmorSystem;
using VCE_VoidShield;
using VCE_SRW;
using VCE_Airburst;
using VCE_NightVision;
using VCE_VirtualizedMagazine;


[assembly: IgnoresAccessChecksTo("Barotrauma")]
[assembly: IgnoresAccessChecksTo("BarotraumaCore")]
[assembly: IgnoresAccessChecksTo("DedicatedServer")]

namespace VanillaComponentsExpanded;

internal enum VceNetworkHeader
{
    Trace = 0,
    Impact = 1,
    AirburstAimDistance = 2
}

public partial class VCEPlugin : IBarotraumaPlugin
{
    internal static readonly IGameNetwork Network = PluginServiceProvider.GetService<IGameNetwork>();
    public static readonly IDebugConsole DebugConsole = PluginServiceProvider.GetService<IDebugConsole>();
    public static readonly ISimpleHookService HookService = PluginServiceProvider.GetService<ISimpleHookService>();
    public static readonly ISettingsService SettingsService = PluginServiceProvider.GetService<ISettingsService>();
    public static readonly IContentFileRegistrar ContentFileRegistrar = PluginServiceProvider.GetService<IContentFileRegistrar>();
    public static readonly IItemComponentRegistrar ItemComponentRegistrar = PluginServiceProvider.GetService<IItemComponentRegistrar>();

    internal static BooleanSetting NightVisionAmbient { get; private set; } = null!;
    private static Harmony harmony;

    private static readonly Type[] ictypes =
    {
        typeof(SwitchableRangedWeapon), typeof(BackpackFedWeapon), typeof(TrajectoryCalculator),
        typeof(VirtualizedMagazine), typeof(VirtualizedMagazineFactory), typeof(VirtualizedMagazineLoader), typeof(VirtualizedProjectile), typeof(VirtualizedAmmoStorage),
        typeof(AirburstProjectile), typeof(NightVision), typeof(SmokeScreen), typeof(SmokeEmitter),
        typeof(ActiveProtectionSystem), typeof(AmmoLoader), typeof(VoidShield)
    };

    public void Init()
    {
        harmony = new("VCEPlugin");
        ContentFileRegistrar.RegisterContentFile<MagazinePrefabFile>();
        ContentFileRegistrar.RegisterContentFile<ArmorPrefabFile>();
        ItemComponentRegistrar.RegisterItemComponents(ictypes);
        Network.RegisterNetworkHeaders<VceNetworkHeader>();
#if CLIENT
        VirtualShotNetwork.RegisterHandlers();
#else
        VCE_Airburst.AirburstNetwork.RegisterHandler();
#endif
        var ambient = new BooleanSetting("vce.nightvision.ambient".ToIdentifier(), true, TextManager.Get("vce.nightvision.ambient"))
        {
            ShowInUI = true,
            SyncMode = SettingSyncMode.ServerAuthority
        };
        SettingsService.RegisterSetting(ambient);
        NightVisionAmbient = SettingsService.RetrieveSetting<BooleanSetting>(ambient.Identifier);
        InitProjectSpecific();
    }

    public partial void InitProjectSpecific();

    public void Dispose()
    {
#if CLIENT
        ArmorDescriptions.Restore();
#endif
        DisposePatchHooks();
        MagazinePresetLibrary.Dispose();
        ProjectileShootDispatcher.Dispose();
        ActiveProtectionSystem.ClearTrackedFlights();
        SmokeScreen.Clear();
        ElementHelper.ClearCache();
    }

    public void OnContentLoaded()
    {
        // Prefab tags must exist before any item instance is created: the sub-editor drag pre-check
        // (Inventory.CanBePutInSlot(ItemPrefab)) only reads Prefab.Tags.
        ElementHelper.ClearCache();
        VirtualizedTags.ApplyPrefabTags();
        // Presets live in the save folder; read them once here, never from the UI.
        MagazinePresetLibrary.Load();
        InitPatchHooks();
        ProjectileShootDispatcher.Init();
    }

    private void InitPatchHooks()
    {
        harmony.PatchAll();
        HookService.RegisterHook<PluginRoundEndedDelegate>(APSHooks.OnRoundEnded);
        HookService.RegisterHook<PluginRoundEndedDelegate>(SmokeScreen.EndRound);
#if CLIENT
        HookService.RegisterHook<PluginRoundEndedDelegate>(OwnerTraceHistory.Clear);
        HookService.RegisterHook<PluginRoundEndedDelegate>(VCE_NightVision.NightVision.EndRound);
        HookService.RegisterHook<PluginOnPostUpdateDelegate>(VCE_NightVision.NightVision.UpdateToggle);
#endif
    }

    private void DisposePatchHooks()
    {
        harmony.UnpatchSelf();
        HookService.DeregisterHook<PluginRoundEndedDelegate>(APSHooks.OnRoundEnded);
        HookService.DeregisterHook<PluginRoundEndedDelegate>(SmokeScreen.EndRound);
#if CLIENT
        HookService.DeregisterHook<PluginRoundEndedDelegate>(OwnerTraceHistory.Clear);
        HookService.DeregisterHook<PluginRoundEndedDelegate>(VCE_NightVision.NightVision.EndRound);
        HookService.DeregisterHook<PluginOnPostUpdateDelegate>(VCE_NightVision.NightVision.UpdateToggle);
        VCE_NightVision.NightVision.ResetClientState();
#endif
    }
}

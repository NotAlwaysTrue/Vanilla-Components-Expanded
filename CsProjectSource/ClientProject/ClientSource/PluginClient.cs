using Barotrauma;
using Barotrauma.Plugins;
using Microsoft.Xna.Framework.Input;
using VCE_NightVision;

namespace VanillaComponentsExpanded;

public partial class VCEPlugin
{
    private static VCEKeySetting switchkeysetting;
    private static VCEKeySetting firemodekeysetting;
    private static IntSetting caculatorstep;
    private static VCEKeySetting? nightVisionToggleSetting;
    private static NightVisionSamplePointSetting? nightVisionSamplePointSetting;
    private static IntSetting? nightVisionTargetBrightnessSetting;
    public static KeyOrMouse SRW_SwitchKey => switchkeysetting.KeyValue;
    public static KeyOrMouse SRW_FireModeSwitchKey => firemodekeysetting.KeyValue;
    public static int SRW_CaculatorStepPerSecond => caculatorstep.Value;
    internal static KeyOrMouse NightVisionToggleKey => nightVisionToggleSetting.KeyValue;
    internal static bool NightVisionSampleAtCharacter => nightVisionSamplePointSetting?.SampleAtCharacter == true;
    internal static int NightVisionTargetBrightness => nightVisionTargetBrightnessSetting?.Value ?? -1;
    public partial void InitProjectSpecific()
    {
        SettingsService.RegisterSetting(new VCEKeySetting($"SRW_SwitchKey".ToIdentifier(), Keys.F.ToString(), label: TextManager.Get("SRW.SwitchKey").Fallback("SRW Switch Key"))
        {
            ShowInUI = true,
            SyncMode = SettingSyncMode.NoSync,
            ToolTip = TextManager.Get("SRW.SwitchKey.ToolTip").Fallback("The key used to switch between projectile/slots")
        });

        SettingsService.RegisterSetting(new VCEKeySetting($"SRW_FireModeSwitchKey".ToIdentifier(), Keys.B.ToString(), label: TextManager.Get("SRW.FireModeSwitchKey").Fallback("SRW FireMode Switch Key"))
        {
            ShowInUI = true,
            SyncMode = SettingSyncMode.NoSync,
            ToolTip = TextManager.Get("SRW.FireModeSwitchKey.ToolTip").Fallback("The key used to switch between firemodes")
        });

        SettingsService.RegisterSetting(new IntSetting($"SRW_CaculatorStepPerSecond".ToIdentifier(), 6, label: TextManager.Get("SRW.CaculatorStepPerSecond").Fallback("SRW Trajectory Caculator Step PerSecond"))
        {
            ShowInUI = true,
            SyncMode = SettingSyncMode.NoSync,
            ToolTip = TextManager.Get("SRW.CaculatorStepPerSecond.ToolTip").Fallback("How many steps will the caculator run every second"),
            Range = (1, 60),
        });

        switchkeysetting = SettingsService.RetrieveSetting<VCEKeySetting>($"SRW_SwitchKey".ToIdentifier());
        firemodekeysetting = SettingsService.RetrieveSetting<VCEKeySetting>($"SRW_FireModeSwitchKey".ToIdentifier());
        caculatorstep = SettingsService.RetrieveSetting<IntSetting>($"SRW_CaculatorStepPerSecond".ToIdentifier())!;

        var nightVisionToggle = new VCEKeySetting("vce.nightvision.toggle".ToIdentifier(), Keys.K.ToString(),
            TextManager.Get("vce.nightvision.toggle"))
        {
            ShowInUI = true,
            ToolTip = TextManager.Get("vce.nightvision.toggle.tooltip")
        };
        SettingsService.RegisterSetting(nightVisionToggle);
        nightVisionToggleSetting = nightVisionToggle;

        nightVisionSamplePointSetting = new NightVisionSamplePointSetting();
        SettingsService.RegisterSetting(nightVisionSamplePointSetting);

        nightVisionTargetBrightnessSetting = new IntSetting("vce.nightvision.targetbrightness".ToIdentifier(), -1,
            TextManager.Get("vce.nightvision.targetbrightness"))
        {
            ShowInUI = true,
            SyncMode = SettingSyncMode.NoSync,
            Range = (-1, 255)
        };
        SettingsService.RegisterSetting(nightVisionTargetBrightnessSetting);
    }
}

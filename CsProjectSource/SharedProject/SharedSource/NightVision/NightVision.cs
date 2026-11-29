using Barotrauma.Items.Components;

namespace VCE_NightVision;

public enum ThermalDisplay { Edge = 3, Full = 4 }

public sealed partial class NightVision : ItemComponent
{
    public Color? Color { get; }
    public float? Gain { get; }
    [Serialize(0.04f, IsPropertySaveable.No)] public float Noise { get; set; }
    [Serialize(1f, IsPropertySaveable.No)] public float GrainSize { get; set; }
    [Serialize(0.04f, IsPropertySaveable.No)] public float Scanline { get; set; }
    [Serialize(1f, IsPropertySaveable.No)] public float ScanlineWidth { get; set; }
    [Serialize(0.22f, IsPropertySaveable.No)] public float Vignette { get; set; }
    [Serialize(0f, IsPropertySaveable.No)] public float Lens { get; set; }
    [Serialize(0.25f, IsPropertySaveable.No)] public float AmbientBoost { get; set; }
    [Serialize(0.2f, IsPropertySaveable.No)] public float FadeTime { get; set; }
    [Serialize(ThermalDisplay.Edge, IsPropertySaveable.No)] public ThermalDisplay ThermalMode { get; set; }
    [Serialize(20000f, IsPropertySaveable.No)] public float ThermalRange { get; set; }
    [Serialize("255,255,255,220", IsPropertySaveable.No)] public Color ThermalLineColor { get; set; }
    [Serialize(2f, IsPropertySaveable.No)] public float ThermalLineThickness { get; set; }
    [Serialize(1f, IsPropertySaveable.No)] public float ThermalStrength { get; set; }
    [Serialize(1f, IsPropertySaveable.No)] public float ThermalBlend { get; set; }
    [Serialize(20, IsPropertySaveable.No)] public int ThermalRefreshRate { get; set; }
    [Serialize(16, IsPropertySaveable.No)] public int MaxThermalTargets { get; set; }
    [Serialize(false, IsPropertySaveable.No)] public bool ShowDead { get; set; }

    public NightVision(Item item, ContentXElement element) : base(item, element)
    {
        Color = element.GetAttributeColor("color");
        float gain = element.GetAttributeFloat("gain", float.NaN);
        Gain = float.IsFinite(gain) && gain >= 0f ? gain : null;
    }
}

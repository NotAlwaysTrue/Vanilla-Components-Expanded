using System.Globalization;
using Barotrauma.Items.Components;

namespace VCE_NightVision;

public enum ThermalDisplay { Edge = 3, Full = 4 }

internal sealed class ThermalSettings(ContentXElement element)
{
    internal ThermalDisplay Mode { get; } = element.GetAttributeEnum("mode", ThermalDisplay.Edge);
    internal float Range { get; } = element.GetAttributeFloat("range", 20000f);
    internal Color LineColor { get; } = element.GetAttributeColor("linecolor", new Color(255, 255, 255, 220));
    internal float LineThickness { get; } = ReadLineThickness(element);
    internal float Strength { get; } = element.GetAttributeFloat("strength", 1f);
    internal float Blend { get; } = element.GetAttributeFloat("blend", 1f);
    internal int RefreshRate { get; } = Math.Clamp(element.GetAttributeInt("refreshrate", 20), 1, 120);
    internal int MaxTargets { get; } = Math.Clamp(element.GetAttributeInt("maxtargets", 16), 0, 32);
    internal bool ShowDead { get; } = element.GetAttributeBool("showdead", false);
    internal bool ForceDraw { get; } = element.GetAttributeBool("forcedraw", false);

    internal float CompositeStrength => Strength * Blend * LineColor.A / 255f;
    internal bool Draw => CompositeStrength > 0 && Mode is ThermalDisplay.Edge or ThermalDisplay.Full;

    private static float ReadLineThickness(ContentXElement element)
    {
        float thickness = element.GetAttributeFloat("linethickness", 2f);
        return float.IsFinite(thickness) ? Math.Clamp(thickness, 1f, 12f) : 2f;
    }
}

public sealed partial class NightVision : ItemComponent
{
    private static readonly Vector2 DefaultGain = new(6f, 16f);

    public Color? Color { get; }
    public float ColorFilterRatio { get; }
    public Vector2 Gain { get; }
    internal ThermalSettings? Thermal { get; }
    [Serialize(0.04f, IsPropertySaveable.No)] public float Noise { get; set; }
    [Serialize(1f, IsPropertySaveable.No)] public float GrainSize { get; set; }
    [Serialize(0.04f, IsPropertySaveable.No)] public float Scanline { get; set; }
    [Serialize(1f, IsPropertySaveable.No)] public float ScanlineWidth { get; set; }
    [Serialize(0.22f, IsPropertySaveable.No)] public float Vignette { get; set; }
    [Serialize(0f, IsPropertySaveable.No)] public float Lens { get; set; }
    [Serialize(0.25f, IsPropertySaveable.No)] public float AmbientBoost { get; set; }

    public NightVision(Item item, ContentXElement element) : base(item, element)
    {
        string? color = element.GetAttribute("color")?.Value;
        Color = string.IsNullOrWhiteSpace(color) ? null : XMLExtensions.ParseColor(color);
        float colorFilterRatio = element.GetAttributeFloat("colorfilterratio", 1f);
        ColorFilterRatio = float.IsFinite(colorFilterRatio) ? Math.Clamp(colorFilterRatio, 0f, 1f) : 1f;
        Gain = ParseGain(element.GetAttribute("gain")?.Value);
        if (element.GetChildElement("thermal") is { } thermal) Thermal = new(thermal);
    }

    private static Vector2 ParseGain(string? value)
    {
        var bounds = value?.Split(',');
        if (bounds is { Length: 2 } &&
            float.TryParse(bounds[0], NumberStyles.Float, CultureInfo.InvariantCulture, out float min) &&
            float.TryParse(bounds[1], NumberStyles.Float, CultureInfo.InvariantCulture, out float max) &&
            float.IsFinite(max) && min > 0f && min <= max)
        {
            return new Vector2(min, max);
        }

        return DefaultGain;
    }
}

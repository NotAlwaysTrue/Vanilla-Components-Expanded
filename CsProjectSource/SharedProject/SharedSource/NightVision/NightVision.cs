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

internal sealed class NightVisionSettings
{
    private static readonly Vector2 DefaultGain = new(6f, 16f);
    internal const float DefaultNoise = 0.04f, DefaultGrainSize = 1f, DefaultScanline = 0.04f,
        DefaultScanlineWidth = 1f, DefaultVignette = 0.22f, DefaultLens = 0f, DefaultAmbientBoost = 0.25f;

    public Color? Color { get; }
    public float ColorFilterRatio { get; }
    public Vector2 Gain { get; }
    internal ThermalSettings? Thermal { get; }
    internal float Noise, GrainSize, Scanline, ScanlineWidth, Vignette, Lens, AmbientBoost;

    internal NightVisionSettings(ContentXElement element)
    {
        string? color = element.GetAttribute("color")?.Value;
        Color = string.IsNullOrWhiteSpace(color) ? null : XMLExtensions.ParseColor(color);
        float colorFilterRatio = element.GetAttributeFloat("colorfilterratio", 1f);
        ColorFilterRatio = float.IsFinite(colorFilterRatio) ? Math.Clamp(colorFilterRatio, 0f, 1f) : 1f;
        Gain = ParseGain(element.GetAttribute("gain")?.Value);
        if (element.GetChildElement("thermal") is { } thermal) Thermal = new(thermal);
    }

    // ItemComponent deserializes these properties for equipment. Afflictions have no item.
    internal static NightVisionSettings FromAffliction(ContentXElement element) => new(element)
    {
        Noise = element.GetAttributeFloat("noise", DefaultNoise),
        GrainSize = element.GetAttributeFloat("grainsize", DefaultGrainSize),
        Scanline = element.GetAttributeFloat("scanline", DefaultScanline),
        ScanlineWidth = element.GetAttributeFloat("scanlinewidth", DefaultScanlineWidth),
        Vignette = element.GetAttributeFloat("vignette", DefaultVignette),
        Lens = element.GetAttributeFloat("lens", DefaultLens),
        AmbientBoost = element.GetAttributeFloat("ambientboost", DefaultAmbientBoost)
    };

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

public sealed partial class NightVision(Item item, ContentXElement element) : ItemComponent(item, element)
{
    internal NightVisionSettings Settings { get; } = new(element);

    public Color? Color => Settings.Color;
    public float ColorFilterRatio => Settings.ColorFilterRatio;
    public Vector2 Gain => Settings.Gain;

    [Serialize(NightVisionSettings.DefaultNoise, IsPropertySaveable.No)]
    public float Noise { get => Settings.Noise; set => Settings.Noise = value; }
    [Serialize(NightVisionSettings.DefaultGrainSize, IsPropertySaveable.No)]
    public float GrainSize { get => Settings.GrainSize; set => Settings.GrainSize = value; }
    [Serialize(NightVisionSettings.DefaultScanline, IsPropertySaveable.No)]
    public float Scanline { get => Settings.Scanline; set => Settings.Scanline = value; }
    [Serialize(NightVisionSettings.DefaultScanlineWidth, IsPropertySaveable.No)]
    public float ScanlineWidth { get => Settings.ScanlineWidth; set => Settings.ScanlineWidth = value; }
    [Serialize(NightVisionSettings.DefaultVignette, IsPropertySaveable.No)]
    public float Vignette { get => Settings.Vignette; set => Settings.Vignette = value; }
    [Serialize(NightVisionSettings.DefaultLens, IsPropertySaveable.No)]
    public float Lens { get => Settings.Lens; set => Settings.Lens = value; }
    [Serialize(NightVisionSettings.DefaultAmbientBoost, IsPropertySaveable.No)]
    public float AmbientBoost { get => Settings.AmbientBoost; set => Settings.AmbientBoost = value; }
}

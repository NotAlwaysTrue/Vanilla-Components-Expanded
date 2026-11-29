# NightVision

- Type: `VCE_NightVision.NightVision : ItemComponent` with client-side rendering
- XML element: `<NightVision>` on an equippable item
- Sources: [NightVision.cs](../CsProjectSource/SharedProject/SharedSource/NightVision/NightVision.cs), [client rendering](../CsProjectSource/ClientProject/ClientSource/NightVision), [NightVision.fx](../CsProjectSource/Shaders/NightVision.fx)
- Settings: `vce.nightvision.toggle` (default `K`) and `vce.nightvision.ambient` (default `true`)

## Overview

Night vision renders for the local player while its switch is enabled and the controlled character wears an eligible device. The goggles can brighten a dark compartment, tint the scene, and optionally highlight nearby characters. The world filter leaves the HUD in its usual colors. The client setting **Toggle Night Vision** accepts a keyboard or mouse binding and switches the whole effect on or off for all goggles. The switch applies across equipment changes for the current round.

## Properties

| Category | Property Name | Property Type | Purpose | Supported Values | Default | Notes |
| --- | --- | --- | --- | --- | --- | --- |
| Equipment | `FadeTime` | float | Time to fade in or out | Seconds | `0.2` | Zero makes the transition immediate |
| Lighting | `AmbientBoost` | float | Minimum light-map intensity per RGB channel | 0–1 | `0.25` | Scaled by the current fade and gated by the server setting |
| Filter | `Color` | Color | Night vision phosphor color | `R,G,B,A` or empty | Omitted | Omit for brightness-only night vision. Use `Color=""` to clear an inherited color |
| Filter | `Gain` | float | Fixed brightness multiplier | Finite, non-negative number | Automatic | Setting a value disables exposure metering. `1` is unity gain |
| Filter | `Noise` | float | Grain amplitude | Non-negative strength | `0.04` | Fixed per device |
| Filter | `GrainSize` | float | Nominal grain size | 1–16 screen pixels | `1` | Two rotated grids reduce visible repetition |
| Filter | `Scanline` | float | Dim alternating pixel rows | 0–1 recommended | `0.04` | Zero disables scanlines |
| Filter | `ScanlineWidth` | float | Width of each dark stripe | 0.5–12 screen pixels | `1` | The gap uses the same width. Fractional coverage smooths subpixel edges |
| Filter | `Vignette` | float | Darken the edges of the image | Non-negative strength | `0.22` | Strongest near the corners |
| Filter | `Lens` | float | Distort the sampled image radially | Number | `0` | Zero preserves the original geometry |
| Thermal | `ThermalMode` | enum | Choose a character overlay | `Edge`, `Full` | `Edge` | Select a glowing outline or a filled silhouette |
| Thermal | `ThermalRange` | float | Maximum target distance from wearer | Display units | `20000` | Also filters by camera viewport with a margin |
| Thermal | `ThermalLineColor` | Color | Overlay color and opacity | `R,G,B,A` | `255,255,255,220` | Colors the outline or the fill |
| Thermal | `ThermalLineThickness` | float | Nominal outline width | 1–12 screen pixels | `2` | Applies to `Edge` |
| Thermal | `ThermalStrength` | float | Intensity of the highlight | Non-negative | `1` | Multiplied by `ThermalBlend` |
| Thermal | `ThermalBlend` | float | Scale the overlay contribution | 0–1 recommended | `1` | Zero suppresses the overlay |
| Thermal | `ThermalRefreshRate` | int | Refresh eligible targets and capture their outlines | 1–120 Hz | `20` | The cached outline follows camera movement between captures |
| Thermal | `MaxThermalTargets` | int | Maximum highlighted characters | 0–32 | `16` | Closest eligible characters first |
| Thermal | `ShowDead` | bool | Include dead characters | Boolean | `false` | Other visibility filters still apply |

## Behavior

- **Automatic exposure.** The GPU averages luminance samples within 50 world units of the mouse cursor, scaled by camera zoom. Gain adapts smoothly within 6×–16×, decreasing faster over bright areas than it increases over dark areas.
- **Color response.** With `Color`, the filter displays amplified luminance in the configured phosphor color and applies the configured grain, scanlines, vignette, and lens distortion. Omit `Color` to amplify the scene's RGB channels equally, limited by the brightest channel to preserve hue. The thermal overlay uses its own settings.
- **Fixed gain.** `Gain` directly scales scene brightness before display limits and configured visual effects. The camera skips exposure metering and the adaptive tone curve. Omitted, negative, or non-finite values use automatic exposure.
- **Ambient light.** The client applies the brightness floor to the completed light map, after rooms and characters have been drawn. This reveals detail inside dark hulls as well as outside. Normal scene lighting still goes through vanilla line-of-sight processing. With `AmbientBoost="0"`, the filter amplifies existing illumination, including the faint halo around the player. Disabling **Allow night vision to raise ambient light** gives all goggles this behavior.
- **Thermal overlay.** `Edge` draws a colored outline with a bright inner halo and a fainter outer halo. `Full` fills the silhouettes of targets and their worn equipment. The device refreshes the target list and mask at the configured rate. A cached mask follows camera movement between captures.
- **Silhouettes.** The mask uses the native wearable layers and interpolated limb poses. Limbs retain their thermal coverage when the normal character draw hides them through a limb setting or worn item. The mask runs at half the scene dimensions with a maximum width or height of 1920 pixels.
- **Eligibility.** The overlay skips the wearer, disabled or removed characters, and characters marked thermally hidden or undetectable. Severed and disabled limbs are excluded. Thermal targets are selected without a per-target line-of-sight check.
- **Wearer.** The item component activates on equip and handles the local toggle in the item's update. Unequipping, dropping, or breaking the active device lets the effect fade out. The renderer selects eligible devices from the controlled character's equipment slots, with priority given to the most recently equipped device.

## Example

Add this component alongside a head-slot `Wearable` to create green goggles with orange thermal edges.

```xml
<NightVision FadeTime="0.4" AmbientBoost="0.25" Color="64,255,90,255"
             Noise="0.04" GrainSize="1" Scanline="0.04" ScanlineWidth="1"
             ThermalMode="Edge" ThermalLineColor="255,120,30,255"
             ThermalRefreshRate="20" ThermalLineThickness="2" />
```

For brightness-only night vision with a fixed 2× multiplier and no thermal overlay, use `<NightVision Gain="2" ThermalStrength="0" />`.

The local test pack includes an example wearable. [Test item XML](../.Test/testItems.xml)

## Notes

The clients embed MGFX v8 effects built with MonoGame 3.7.1. Recompile the shader with 2MGFX using `/Profile:DirectX_11` for Windows and `/Profile:OpenGL` for Linux and macOS. The DirectX pixel input signature must match SpriteBatch's vertex output order (`SV_Position`, `COLOR0`, `TEXCOORD0`). If loading fails, the client logs the error. The fallback uses the game's monochrome effect for devices with a phosphor color and the brightness floor for brightness-only devices.

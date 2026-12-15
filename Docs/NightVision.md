# NightVision

- Type: `VCE_NightVision.NightVision : ItemComponent` with client-side rendering
- XML element: `<NightVision>` directly inside a device `<Item>` or an `<Affliction>` definition
- Sources: [NightVision.cs](../CsProjectSource/SharedProject/SharedSource/NightVision/NightVision.cs), [client rendering](../CsProjectSource/ClientProject/ClientSource/NightVision), [NightVision.fx](../CsProjectSource/Shaders/NightVision.fx)
- Settings: `vce.nightvision.toggle` (default `K`), `vce.nightvision.samplepoint` (default `Cursor`), `vce.nightvision.targetbrightness` (default `-1`) and `vce.nightvision.ambient` (default `true`)

## Overview

Night vision renders for the local player while its switch is enabled and the controlled character wears an eligible device or has an active night vision affliction. It can brighten a dark compartment, tint the scene, and optionally highlight nearby characters. The world filter leaves the HUD in its usual colors. **Toggle Night Vision** accepts a keyboard or mouse binding and cycles through night vision with thermal imaging, night vision only, and off. Sources without an active thermal configuration switch between night vision and off. Each round starts with night vision and thermal imaging enabled. The selected mode persists across equipment and affliction changes.

## Properties

| Category | Property Name | Property Type | Purpose | Supported Values | Default | Notes |
| --- | --- | --- | --- | --- | --- | --- |
| Lighting | `AmbientBoost` | float | Minimum light-map intensity per RGB channel | 0–1 | `0.25` | Gated by the server setting |
| Filter | `Color` | Color | Phosphor color and target luminance | `R,G,B,A` or empty | Omitted | RGB supplies the tint. Alpha sets the exposure target. Use `Color=""` to clear an inherited color |
| Filter | `ColorFilterRatio` | float | Blend from scene colors to the phosphor tint | 0–1 | `1` | `0` preserves scene colors and `1` applies the full tint. Requires `Color`. Values outside the range are clamped |
| Filter | `Gain` | float pair | Automatic brightness multiplier range | `min,max`, both finite and greater than zero, with `min <= max` | `6,16` | `1` is unity gain. Missing or invalid values use the default range |
| Filter | `Noise` | float | Grain amplitude | Non-negative strength | `0.04` | Fixed per device |
| Filter | `GrainSize` | float | Nominal grain size | 1–16 screen pixels | `1` | Two rotated grids reduce visible repetition |
| Filter | `Scanline` | float | Dim alternating pixel rows | 0–1 recommended | `0.04` | Zero disables scanlines |
| Filter | `ScanlineWidth` | float | Width of each dark stripe | 0.5–12 screen pixels | `1` | The gap uses the same width. Fractional coverage smooths subpixel edges |
| Filter | `Vignette` | float | Darken the edges of the image | Non-negative strength | `0.22` | Strongest near the corners |
| Filter | `Lens` | float | Distort the sampled image radially | Number | `0` | Zero preserves the original geometry |

### Thermal sub-element

Add `<Thermal />` inside `<NightVision>` to enable thermal rendering with the defaults below.

| Property | Type | Supported values | Default | Notes |
| --- | --- | --- | --- | --- |
| `Mode` | enum | `Edge`, `Full` | `Edge` | Select a glowing outline or a filled silhouette |
| `Range` | float | Display units | `20000` | Maximum distance from wearer. The normal filter also checks the camera viewport with a margin |
| `LineColor` | Color | `R,G,B,A` | `255,255,255,220` | Color and opacity of the outline or fill |
| `LineThickness` | float | 1–12 screen pixels | `2` | Applies to `Edge` |
| `Strength` | float | Non-negative | `1` | Highlight intensity, multiplied by `Blend` |
| `Blend` | float | 0–1 recommended | `1` | Zero suppresses the overlay |
| `RefreshRate` | int | 1–120 Hz | `20` | Target selection and mask refresh rate |
| `MaxTargets` | int | 0–32 | `16` | Closest eligible characters first |
| `ShowDead` | bool | Boolean | `false` | Include dead characters during normal selection |
| `ForceDraw` | bool | Boolean | `false` | Include all loaded living characters, including the wearer, at each refresh |

## Behavior

- **Automatic exposure.** The GPU averages luminance samples within 50 world units of the selected sampling point, scaled by camera zoom. Choose `Cursor` or `Character` in the client settings. `Character` centers the sample on the controlled character's draw position and falls back to the cursor when the character has no drawable pose. Gain adapts smoothly within the configured range, decreasing faster over bright areas than it increases over dark areas.
- **Target luminance.** The client setting **Night Vision Target Brightness** overrides the metering target on all devices. Values from `0` to `255` map to `0` to `1` before tone mapping, and the device's `Gain` range still bounds the result. Zero selects the minimum gain. The default `-1` uses the device's `Color` alpha or chooses the target from scene brightness when `Color` is omitted or empty.
- **Color response.** With `Color`, `ColorFilterRatio` blends the scene colors with the configured phosphor color. The exposure target, grain, scanlines, vignette, and lens distortion apply at every ratio. Omit `Color` to amplify the scene's RGB channels equally, limited by the brightest channel to preserve hue. The thermal overlay uses its own settings.
- **Ambient light.** The client applies the brightness floor to the completed light map. This reveals detail inside dark hulls as well as outside. Set `AmbientBoost="0"` or disable **Allow night vision to raise ambient light** to amplify the available scene lighting. The vanilla character halo returns as soon as night vision is inactive. Normal scene lighting still goes through vanilla line-of-sight processing.
- **Thermal overlay.** `Edge` draws a colored outline with a bright inner halo and a fainter outer halo. `Full` fills the silhouettes of targets and their worn equipment. The device refreshes the target list and mask at the configured rate. A cached mask follows camera movement between captures.
- **Silhouettes.** The mask uses the native wearable layers and interpolated limb poses. Limbs retain their thermal coverage when the normal character draw hides them through a limb setting or worn item. The mask runs at half the scene dimensions with a maximum width or height of 1920 pixels.
- **Eligibility.** Normal selection skips the wearer, disabled or removed characters, and characters marked thermally hidden or undetectable. `ForceDraw` bypasses these visibility rules, the distance and viewport filters, and the target count limit. It always excludes dead and removed characters. Thermal targets are selected without a per-target line-of-sight check.
- **Priority.** The most recently equipped usable device takes priority. Next comes the first usable device inside worn gear, in character slot, container and item order. The strongest active night vision affliction supplies the fallback settings. Only one filter renders at a time.
- **Required items.** On equipment, add `<RequiredItem>` directly under `<NightVision>` to gate activation and rendering. The component checks non-optional requirements using the game's related-item rules. If a requirement stops matching, the device stops rendering. It can resume when the requirement is met again and the switch is still on. A failed attempt to switch on displays the requirement's `Msg` if configured.

## Devices inside worn gear

A device can provide night vision and thermal imaging from a slot inside a worn helmet, headset, inner garment or outer suit (`Head`, `Headset`, `InnerClothes`, `OuterClothes`). The game checks each container on the worn item, including stacks. It skips backpacks (`Bag`), ordinary inventory slots, hand-held containers and containers inside containers.

Keep `<NightVision>` on the device. The host only needs an `<ItemContainer>` that accepts it. Both items must be intact and enabled. A `Contained` battery requirement applies to the device's own inventory. Removing either item or exhausting a required battery makes the next eligible source take over without changing the selected mode.

## Affliction example

Place one `<NightVision>` directly under the affliction definition in an afflictions file, alongside any `<Effect>` elements. The filter becomes available when strength is positive and reaches `ActivationThreshold`. It stops when strength falls below that threshold, reaches zero, or the affliction is removed. The same filter and thermal settings work without any equipped item. Item requirements apply only to equipment.

```xml
<Afflictions>
  <Affliction identifier="example_nightvision" type="buff" isbuff="true"
              maxstrength="100" activationthreshold="5">
    <NightVision Gain="2,8" AmbientBoost="0.25">
      <Thermal Mode="Edge" />
    </NightVision>
  </Affliction>
</Afflictions>
```

Apply `example_nightvision` at strength 5 or higher to enable it. Omit `<Thermal />` for night vision alone.

## Equipment example

Add this component alongside a head-slot `Wearable` for a partial green tint with orange thermal edges.

```xml
<NightVision AmbientBoost="0.25" Color="64,255,90,51" ColorFilterRatio="0.5"
             Noise="0.04" GrainSize="1" Scanline="0.04" ScanlineWidth="1">
  <Thermal Mode="Edge" LineColor="255,120,30,255" RefreshRate="20"
           LineThickness="2" />
</NightVision>
```

For brightness-only night vision with an automatic 2×–8× multiplier, use `<NightVision Gain="2,8" />`. To force the thermal overlay to draw living characters, add `<Thermal ForceDraw="true" />` inside `<NightVision>`.

Use `<RequiredItem Items="batterycell" Type="Contained" />` inside `<NightVision>` on a device with an item container to require a charged battery cell. Use `Type="Picked"` for an item in the wearer's inventory or `Type="Equipped"` for a worn or held item.

In the [local test pack](../.Test/testItems.xml), insert `vcenightvisiontest` or `vcenightvisionedge` into `vcenightvisionhelmet`. Wear the helmet and cycle modes with the toggle key. With no other source active, moving the goggles to a backpack or removing the helmet should clear the filter.

## Notes

The clients embed MGFX v8 effects built with MonoGame 3.7.1. Recompile the shader with 2MGFX using `/Profile:DirectX_11` for Windows and `/Profile:OpenGL` for Linux and macOS. The DirectX pixel input signature must match SpriteBatch's vertex output order (`SV_Position`, `COLOR0`, `TEXCOORD0`). If loading fails, the client logs the error. The fallback uses the game's monochrome effect for devices with a phosphor color and a positive `ColorFilterRatio`. Devices with no tint or a zero ratio use the brightness floor alone.

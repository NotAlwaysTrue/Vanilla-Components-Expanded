# VoidShield

- Type: `VCE_VoidShield.VoidShield : ItemComponent` (shared) plus a client-side drawing part
- XML element: `<VoidShield>`
- Sources: `SharedSource/VoidShield/`, `ClientSource/VoidShield/`

## Overview

An active shield follows its item and intercepts hitscan rays, physical projectiles, thrown items, explosions
and melee attacks. Interceptions apply the shield item's `OnUse` status effects. There is no built-in cost,
cooldown or team filter. A shield with no valid shape or with `ShieldActive="false"` intercepts nothing.

The collider uses `Physics.CollisionProjectile` for ray queries. It ignores gravity and has fixed rotation.
Its contact mask keeps the shield from pushing other bodies.

## Properties

| Category | Property Name | Property Type | Purpose | Supported Values | Default | Notes |
| --- | --- | --- | --- | --- | --- | --- |
| Collider | `width` | float | Rectangular collider width (pixels / display units) | Non-negative | `0` | Ignored when `radius > 0` |
| Collider | `height` | float | Rectangular collider height (pixels / display units) | Non-negative | `0` | Ignored when `radius > 0` |
| Collider | `radius` | float | Circular collider radius (pixels / display units) | Non-negative | `0` | Above zero the collider becomes a circle and `width`/`height` are ignored |
| Collider | `offset` | Vector2 | Offset of collider and sprite from the item center (pixels) | `x,y` | `0,0` | Rotates together with the item |
| Visual | `alwaysdraw` | bool | Draw the shield sprite even when the item is stowed in a container | `true` / `false` | `false` | Client only; still requires `ShieldActive = true` |
| StatusControl | `shieldactive` | bool | Whether the shield is active | `true` / `false` | `false` | Editable in game; active = collider enabled + sprite drawn |
| Sprite | `<Sprite>` subelement | element | Shield sprite | A complete `<Sprite ... />` element | none | Without it the shield only collides, it is invisible |

## Behavior

### Collider

- On construction the pixel values are converted with `ConvertUnits.ToSimUnits` and a dynamic body is created; when
  active it is immediately placed at `item position + rotated offset` via `SetTransformIgnoreContacts`.
- `Update`, `Move` and `UpdateBroken` all call `SyncCollider()`, and `UpdateWhenInactive => true`, so the collider
  **follows every frame even while the component is inactive**.
- With width or height 0 (and `radius = 0`) no body is created and intercepts nothing.
- `RemoveComponentSpecific` destroys the body.

### Intercepting hitscan shots

Vanilla and virtualized hitscan rays stop at the first active shield encountered in the sorted hits.
Targets before the shield keep their hits. Each intercepted ray triggers `OnUse` once, even when the
projectile could penetrate more targets. The client ends the tracer at the shield surface.

### Physical projectiles and throws

The shield checks the path of each airborne item's center during a physics step and the contact points
accepted by the game. This catches a fast item crossing a thin shield within one step. A grazing edge
alone can miss. The server or single-player game removes the intercepted item, including its contents,
and applies `OnUse` once. No ActiveProtectionSystem item is required.

If an item has both `Throwable` and `Projectile`, the shield uses the component that started the flight.

### Explosions

- **Outside the shield** — a blast only loses effects on targets whose path from the blast center
  crosses the shield. Exposed targets on the near side keep their normal damage and impulse.
- **Inside or on the boundary** — the shield triggers `OnUse` and contains the blast. Outside targets
  receive zero damage and impulse. Inside targets keep their normal damage and impulse.
- Each shield triggers at most once per explosion. With overlapping shields, a blast inside multiple
  shields can reach only targets inside all of them. Each limb, item and submarine wall section is
  checked separately. Covered limbs keep their share of the damage calculation so exposed limbs do
  not take extra damage.
- The checks also cover explosion-driven item fire effects and EMP. Terrain damage, ballast flora,
  repair effects, sound and camera shake retain vanilla behavior.

### Melee

Handheld melee checks the path from the attacker's aim origin to each accepted contact. Blocked hits
skip the normal impact and trigger `OnUse` once per shield per swing. Non-ranged limb attacks check
the path from the attacker's body through the striking limb to the target and retain the attack cooldown.

### Drawing (client)

- `Draw` draws the sprite during normal item drawing; the sprite is only drawn when `ShieldActive = true`.
- The `Item.DrawDecorativeSprites` patch also draws shields **inside an item container**.
- For `alwaysdraw = true` and `ShieldActive = true`, the `Item.IsVisible` patch enables direct drawing if a
  container or slot in the chain hides the item.
- The client and server capture the position and angle of the shield item relative to the outermost container
  when Barotrauma lays out the contents. Between layout updates the collider follows that container's physics
  transform and the sprite follows its draw transform. The shield offset rotates with the slot.
- Setting `alwaysdraw = false` hides the stowed sprite without disabling the active collider.
- With `GameMain.DebugDraw` enabled the collider is drawn green (active) / red (inactive).

## Example

```xml
<Item identifier="sample_void_shield" ...>
  <Body width="24" height="24" density="10" />

  <VoidShield width="120" height="160" offset="0,40"
              shieldactive="true" alwaysdraw="true">
    <StatusEffect type="OnUse" target="This" condition="-1" disabletimescaling="true" />
    <Sprite texture="%ModDir%/Textures/shield.png"
            sourcerect="0,0,128,128" origin="0.5,0.5" depth="0.6" />
  </VoidShield>

  <Holdable slots="Any,LeftHand" ... />
</Item>
```

## Notes

- The example spends one condition point per `OnUse`. Set `ShieldActive` to false explicitly to switch off a depleted shield.
- Characters and water can pass through the shield. Ordinary ray and flight checks detect entry from outside.
- `width`/`height`/`radius`/`offset` are display units (pixels). The game divides them by 100 to convert them to metres.

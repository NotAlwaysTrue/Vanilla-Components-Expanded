# VoidShield

- Type: `VCE_VoidShield.VoidShield : ItemComponent` (shared) plus a client-side drawing part
- XML element: `<VoidShield>`
- Sources: `SharedSource/VoidShield/VoidShield.cs`, `SharedSource/VoidShield/HarmonyPatch.cs`,
  `ClientSource/VoidShield/VoidShield.cs`, `ClientSource/VoidShield/Patch.cs`

## Overview

Creates a dedicated Farseer physics body as a shield on the item; **hitscan projectiles** that hit that body are treated
as intercepted. The shield can be toggled at any time: when off the collider is disabled and the sprite is not drawn;
when on it follows the item's position and rotation every frame.

- The collider uses `Physics.CollisionProjectile` for ray queries. Its contact mask excludes physical rounds.
- Physics: `IgnoreGravity = true`, `FixedRotation = true`; it does not push items around
- With zero size, or with `ShieldActive = false`, it does not collide at all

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

The transpiler on `Projectile.DoHitscan` inserts a check before every hit callback:

1. If the hit fixture's `UserData` is a `VoidShield`, the shield item gets `ActionType.OnUse` status effects;
2. The ray exits the hit loop immediately, including when it could otherwise hit multiple targets.

Virtualized projectiles use the same shield check in their own hit loop.

So the shield only intercepts **hitscan projectiles**; physical (non-hitscan) rounds pass through it.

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
    <Sprite texture="%ModDir%/Textures/shield.png"
            sourcerect="0,0,128,128" origin="0.5,0.5" depth="0.6" />
  </VoidShield>

  <Holdable slots="Any,LeftHand" ... />
</Item>
```

## Notes

- Only projectiles with `hitscan="true"` are intercepted; for physical rounds and throwables use
  [ActiveProtectionSystem.md](ActiveProtectionSystem.md).
- The collider is synced to the item every frame, so **do not** treat it as a solid wall for water or characters: it only participates in ray queries.
- `width`/`height`/`radius`/`offset` are display units (pixels); internally they are divided by 100 into metres.

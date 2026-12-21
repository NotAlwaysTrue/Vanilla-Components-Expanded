# SmokeScreen

Attach this component to a dedicated, bodyless item. Spawn that item at the point where smoke should start. The cloud follows the submarine it spawns in. It has no physics fixture and expires after a fixed time.

## Example

The test package contains the full [grenade and cloud definitions](../.Test/testItems.xml). Enable `VCETESTPACK` above `Vanilla_Components_Expanded`, then spawn `vce_test_smokegrenade`. Throw it using the normal grenade controls. The released grenade leaves temporary `vce_test_smoketrail` items along its path. After about two seconds it breaks, spawns `vce_test_smokecloud` and disappears. It has no explosive damage effect.

```xml
<SmokeScreen Radius="190" ParticleScale="3.6" Duration="12" ExpansionTime="1" DissipationTime="2"
             SegmentCount="12" BlockVision="true" BlockLight="true"
             BlockAIVisibility="true" BlockAITurretVisibility="true"
             BlockAIItemDetection="true" InternalVisibilityRange="0"
             PreserveLastKnownPosition="true" RemoveOnEnd="true">
  <SmokeParticle Identifier="smoke" Color="126,139,148,255" Count="32" AnimationSpeed="0.42"
                 RotationSpeed="0.06" DistributionRadius="0.76" StartScale="1.25" EndScale="1.65"
                 RiseSpeed="0.2" Alpha="0.90" />
  <SmokeParticle Identifier="smoke" Color="175,185,189,255" Count="12" AnimationSpeed="0.32"
                 RotationSpeed="-0.08" DistributionRadius="0.94" StartScale="0.85" EndScale="1.2"
                 RiseSpeed="0.35" Alpha="0.52" />
</SmokeScreen>
```

## SmokeParticle

Place up to eight layers inside each cloud's `SmokeScreen`. The client draws the first eight in XML order. Omitting all layers selects one layer with the defaults below. Set `ParticleScale="0"` to hide the entire surface or `Count="0"` to hide one layer. The cloud still blocks sight and light according to its own settings.

| Attribute | Default | Range and meaning |
| --- | --- | --- |
| Identifier | smoke | Particle prefab. Uses its first sprite or sprite sheet, with a fallback to `smoke` |
| Color | 122,136,144,255 | RGBA tint. The fourth channel multiplies Alpha |
| Count | 40 | 0–256 sprites per layer |
| Scale | 1 | 0–8 multiplier for this layer |
| StartScale / EndScale | 1.1 / 1.5 | 0–8. Sprite width in cloud radii at the start and end of each cycle, before multipliers |
| DistributionRadius | 0.74 | 0–2. Radius of the sprite center distribution in cloud radii |
| AnimationSpeed | 0.42 | 0–20 cycles per second. Zero freezes the cycle at each sprite's initial phase |
| RotationSpeed | 0.06 | −20 to 20 radians per second. Negative reverses rotation |
| RiseSpeed | 0.2 | −4 to 4 cloud radii of vertical travel per cycle. Negative moves downward |
| Alpha | 1 | 0–1 peak opacity. Each sprite fades in and out over its cycle |

Sprite width follows the current cloud radius multiplied by the interpolated size, layer `Scale` and global `ParticleScale`. Values above 1 for the global scale also extend the soft outer fade by 25% per extra unit, capped at 30% of the current radius. This lets the dense part cover the light edges. The gameplay radius stays fixed. The client clips the complete animated surface, including the fade, at walls and room boundaries. The prefab supplies artwork only. Its physics, emitters and lifetime do not run.

### Diagnostics

Toggle `debugai` and move the mouse near a cloud. Cyan marks its center and radius, orange-red marks directions cut off by walls, and gold traces its current light edges. The lower left shows visible and total cloud counts, submitted sprites, and the closest cloud's item ID, radius, remaining lifetime, particle scale, flags and geometry counts. The flags report component settings. The game's debug command disables normal lighting and LOS while active. Toggle it off to inspect the actual shadows.

## SmokeEmitter

Attach the emitter to the moving item. Give each deposited cloud its own bodyless prefab. Use the grenade's existing `Throwable` release effect to invoke `Use` after the item leaves the inventory. The main cloud at detonation is optional and is spawned separately by the grenade XML.

```xml
<!-- On the moving grenade -->
<SmokeEmitter CloudIdentifier="vce_test_smoketrail" EmissionDistance="72"
              EmissionDuration="3" MaxClouds="24" />

<!-- On the independent trail prefab -->
<SmokeScreen InitialRadius="38" Radius="68" Duration="4.5" ExpansionTime="0.25"
             DissipationTime="0.65" SegmentCount="8" />
```

| Property | Default | Behavior |
| --- | --- | --- |
| CloudIdentifier | Empty | Required item prefab identifier for a deposited smoke cloud |
| EmissionDistance | 72 | Display units of travel between samples. Minimum 1 |
| EmissionDuration | 3 | Seconds of emission after use. Removal of the emitter stops sampling |
| MaxClouds | 24 | Limit per activation, clamped to 1–64 |

The authority deposits a first cloud at release and interpolates additional positions along the path in submarine coordinates. Unused distance carries over between updates. Stationary items do not keep spawning clouds. Inventory pickup stops emission. A submarine change, a jump exceeding 500 units per update, or a wall crossing starts a separate segment. Previously deposited clouds expire independently. The engine replicates them through normal item spawn and removal events.

For continuous fresh smoke, choose an initial diameter slightly greater than the emission distance to allow for item coordinate rounding. The test grenade leaves a short trail and a separate 12-second main cloud. A thrower standing in the initial cloud can lose sight immediately.

## SmokeScreen properties

| Category | Property name | Property type | Purpose | Supported values | Default | Notes |
| --- | --- | --- | --- | --- | --- | --- |
| Size | Radius | float | Maximum radius | Positive display units | 250 | Capped at 5000 |
| Size | InitialRadius | float | Starting radius | Nonnegative display units | 0 | Limited to Radius |
| Timing | Duration | float | Total lifetime | Positive seconds | 15 | Includes growth and fade |
| Timing | ExpansionTime | float | Grow from InitialRadius | Seconds | 1 | Zero starts at full radius |
| Timing | DissipationTime | float | Shrink to zero | Seconds | 2 | Zero ends abruptly |
| Rendering | SegmentCount | int | Base number of light shadow edges | 4–24 | 12 | Wall clipping can add edges. Player LOS and AI use the clipped disk |
| Rendering | ParticleScale | float | Scale all particle layers | 0–8 | 1 | Affects sprite size and the soft rim only |
| Rendering | BlockVision | bool | Cast player LOS shadows | true / false | true | Follows the player's LOS mode |
| Rendering | BlockLight | bool | Cast light shadows | true / false | true | Ambient light and lights with shadows disabled can remain visible |
| AI | BlockAIVisibility | bool | Filter character vision and creature acquisition | true / false | true | Stops live combat tracking while hidden |
| AI | BlockAITurretVisibility | bool | Filter crew and automatic turret targeting | true / false | true | Manual firing is unchanged |
| AI | BlockAIItemDetection | bool | Filter searches for loose items | true / false | true | Inventory, stored items and explicitly assigned tasks retain their normal handling |
| AI | InternalVisibilityRange | float | Allow close AI vision when both points are inside | Nonnegative display units | 0 | Zero blocks sight even between nearby points in smoke |
| AI | PreserveLastKnownPosition | bool | Retain a creature's previous target memory | true / false | true | Hidden targets cannot refresh remembered coordinates through normal perception |
| Lifecycle | RemoveOnEnd | bool | Remove the host item on expiry | true / false | true | Temporary hosts are excluded from saves. Set to false for a permanent fixture |

## Behavior and integration

- The component starts active unless `IsActive="false"` is specified. Use a fixed host. The authority spawns and removes the cloud through ordinary item events. Each game instance measures age from activation.
- AI tests the finite segment between the observer and the target against each cloud in world coordinates. A cloud entirely behind the target has no effect. The client projects the clipped circle directly into the native LOS texture. The eye inside a cloud loses LOS across the texture, subject to the selected LOS mode. The light pass still uses native shadow edges. If a future game build changes the LOS injection point, a warning indicates fallback to the native edges.
- The filters apply to visual decisions. Sound, damage reports, orders and known inventory can still provide information. A bot can investigate an old location or select another visible enemy. Other mods that implement their own perception may need separate integration.
- General physics, projectile, navigation and interaction queries retain their original behavior. The component does not change the global result of `Character.CanSeeTarget` for arbitrary callers.
- A player inside the cloud may still see nearby objects within its perimeter.

## Walls and openings

The smoke radius is a maximum reach. An intact solid wall or closed door cuts off the cloud on the far side, including partitions inside one Hull. The component queries the collision shapes of nearby structures and doors. The same faces limit AI perception, player LOS, and light shadows. Smoke cannot travel around corners. A fully open passable door or a missing wall section lets smoke reach points in a direct line from the source. Closing the door or repairing a section updates the boundary while the cloud is active.

Place the emitter at the actual release point. An XML spawn offset can put the source on the wrong side of a thin wall. A source embedded in solid geometry is suppressed. The example grenade uses no positional offset.

Platforms, stairs, repair sensors and purely decorative sprites do not seal the cloud. This component does not model gas flow. The animated surface is drawn in the viewer's room only when an unobstructed line to the source exists. Through an open doorway the adjacent room can still receive LOS and light shadows.

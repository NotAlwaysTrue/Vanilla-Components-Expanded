# SmokeScreen

Attach this component to a dedicated, bodyless item. Spawn that item at the point where smoke should start. The cloud follows the submarine it spawns in. It has no physics fixture and expires after a fixed time.

## Example

The test package contains the full [grenade and cloud definitions](../.Test/testItems.xml). Enable `VCETESTPACK` above `Vanilla_Components_Expanded`, then spawn `vce_test_smokegrenade`. Throw it using the normal grenade controls. The released grenade leaves temporary `vce_test_smoketrail` items along its path. After about two seconds it breaks, spawns `vce_test_smokecloud` and disappears. It has no explosive damage effect.

```xml
<SmokeScreen Radius="190" ParticleScale="2.0" Duration="12" ExpansionTime="1" DissipationTime="2"
             SegmentCount="12" BlockVision="true" BlockLight="false"
             BlockAIVisibility="true" BlockAITurretVisibility="true"
             BlockAIItemDetection="true" InternalVisibilityRange="0"
             PreserveLastKnownPosition="true" RemoveOnEnd="true">
  <ParticleEmitter particle="mist" particlespersecond="10" particleamount="10" emitinterval="3"
                   anglemin="0" anglemax="360" distancemax="55" velocitymin="5" velocitymax="24"
                   scalemin="5.2" scalemax="6.1" colormultiplier="0.47,0.52,0.56,1" />
  <ParticleEmitter particle="smoke" particlespersecond="6" anglemin="0" anglemax="360"
                   distancemin="30" distancemax="100" velocitymin="5" velocitymax="28"
                   scalemin="2.8" scalemax="3.9" colormultiplier="0.8,0.87,0.93,0.9" />
</SmokeScreen>
```

## ParticleEmitter

Place ordinary Barotrauma `ParticleEmitter` elements directly inside `SmokeScreen`. Each cloud owns independent vanilla emitters. The game manages emission timing, the particle pool, prefab animation, motion, collision and lifetime. Emitters with an `id` are registered on the component. Without an emitter the component supplies a vanilla `smoke` emitter at 12 particles per second with scale 4–6. Use `ParticleScale="0"` for an invisible screen.

| Native attribute | Usage |
| --- | --- |
| `particle` | Particle prefab identifier, e.g. `mist` or `smoke` |
| `particlespersecond` | Continuous emission rate |
| `particleamount`, `emitinterval` | Burst size and seconds between bursts. Without a positive interval, the burst repeats on every update |
| `initialdelay` | Delay in seconds before emission |
| `anglemin`, `anglemax` | Direction range in degrees |
| `distancemin`, `distancemax` | Initial distance from the cloud center in display units |
| `velocitymin`, `velocitymax` | Initial speed range |
| `scalemin`, `scalemax`, `scalemultiplier` | Random scale range and per-axis scaling |
| `colormultiplier` | RGBA multiplier with components from 0 to 1 |
| `lifetimemultiplier` | Multiplier applied to the prefab lifetime |

The former `SmokeParticle` schema has been retired. Migrate each layer to a `ParticleEmitter`. Replace `Identifier` with `particle` and specify a rate or burst. The live count depends on the rate, lifetime and game particle limit. Define the animation and size curve in the particle prefab. The cloud's `ParticleScale` multiplies the initial size of newly emitted particles.

Smoke particles use the game's `Particle.Draw` after the LOS pass so the smoke stays visible in front of its own shadow. A sprite can extend past the gameplay radius and across Hull boundaries on the same submarine. Removing the cloud also removes its remaining particles. Particle limits and visibility have no effect on AI or LOS checks.

The test grenade's main cloud and trail both set `BlockLight="false"`. They obscure player and AI sight without casting a shadow on the light map. Other clouds can opt into light blocking with `BlockLight="true"`.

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
             DissipationTime="0.65" BlockLight="false" ParticleScale="2.0">
  <ParticleEmitter particle="mist" particlespersecond="5" particleamount="8" emitinterval="3"
                   anglemin="0" anglemax="360" distancemax="20" velocitymin="2" velocitymax="10"
                   scalemin="1.85" scalemax="2.2" colormultiplier="0.49,0.54,0.58,1" />
</SmokeScreen>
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
| Rendering | ParticleScale | float | Scale emitted particles | 0–8 | 1 | Multiplies the initial size at emission |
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

Platforms, stairs, repair sensors and purely decorative sprites do not seal the cloud. This component does not model gas flow. A smoke pixel is visible only if both the smoke source and the viewer's eye have a clear path to it. An open doorway can reveal part of the smoke even when the door frame hides the source. Closing the door hides the smoke on the other side.

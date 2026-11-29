# AirburstProjectile

- Type: `VCE_Airburst.AirburstProjectile : Projectile`
- XML element: `<AirburstProjectile>` on ammunition with a physics body
- Sources: [AirburstProjectile.cs](../CsProjectSource/SharedProject/SharedSource/Airburst/AirburstProjectile.cs), [AirburstBallistics.cs](../CsProjectSource/SharedProject/SharedSource/Airburst/AirburstBallistics.cs), [AirburstNetwork.cs](../CsProjectSource/SharedProject/SharedSource/Airburst/AirburstNetwork.cs)

## Overview

An airburst round samples the distance from its launch position to the shooter's cursor when fired. Moving the cursor afterward leaves that shot's fuse setting unchanged.

## Properties

Put fuse settings on `<airburst>` inside the projectile. If that child is absent, the component reads them from `<AirburstProjectile>` itself. Vanilla projectile properties such as `launchimpulse` and `removeonhit`, and child elements such as `<StatusEffect>`, belong on the projectile. Set `gravityscale`, `lineardamping`, `angulardamping`, and `waterdragcoefficient` on the item's `<Body>`. Omitted attributes use the game's body defaults.

| Category | Property Name | Property Type | Purpose | Supported Values | Default | Notes |
| --- | --- | --- | --- | --- | --- | --- |
| Fuse | `fusemode` | enum | How the round measures its range | `Arc`, `Chord`, `Time` | `Time` | See Behavior below |
| Fuse | `maxlifetime` | float | Independent time limit | Seconds | `0` | A positive value triggers a burst even without a programmed range |
| Impact | `detonateonimpact` | bool | Give a queued physical hit priority over the fuse | `true` / `false` | `true` | Vanilla `removeonhit` also gives the hit priority |
| Impact | `targetstatuseffecttype` | ActionType | Status effects to run on a fuse or lifetime burst | Vanilla action type | `OnAbility` | Matches the `type` on the projectile's `<StatusEffect>` |

## Behavior

- **Arc** adds the distance the projectile travels between physics updates, measured in world space. **Chord** measures straight-line separation from the original launch position. On a curved flight path, the chord can stay short even while the round covers substantial distance.
- **Time** uses launch velocity, gravity, and linear damping to predict how long it will take to travel the programmed path length. Later changes to the flight path can shift the burst point.
- In multiplayer, the server programs the fuse when it receives the shooter's valid range report for the ammunition instance. The server caches reports that arrive before launch for up to two seconds and can accept a report after launch while the projectile is still active. With no report, the shot has no programmed distance or travel time. Single-player uses the local cursor, and `maxlifetime` applies independently.

## Example

This fragment gives a physical round a five-second lifetime. Add the physics attributes to the existing `<Body>` and replace the ammunition's vanilla `<Projectile>` with `<AirburstProjectile>`.

```xml
<Body width="38" height="15" density="30" gravityscale="0" lineardamping="0" waterdragcoefficient="0" />
<AirburstProjectile launchimpulse="10" removeonhit="true">
  <airburst maxlifetime="5" targetstatuseffecttype="OnAbility" />
  <StatusEffect type="OnAbility" target="This">
    <Explosion range="150" force="5" />
  </StatusEffect>
</AirburstProjectile>
```

Add an `OnImpact` effect for physical hits. Set `targetstatuseffecttype="OnImpact"` to use that same effect for both a physical hit and an airburst. Each ammunition item uses one physical projectile.

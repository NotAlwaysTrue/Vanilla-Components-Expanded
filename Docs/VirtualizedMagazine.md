# VirtualizedMagazine

- Main type: `VCE_VirtualizedMagazine.VirtualizedMagazine : ItemContainer`
- XML elements: `<VirtualizedMagazine>` (plus `<VirtualizedMagazineFactory>`, `<VirtualizedMagazineLoader>`,
  `<VirtualizedAmmoStorage>`, `<VirtualizedProjectile>`)
- Sources: `SharedSource/VirtualizedMagazine/` (`VirtualizedMagazine.cs`, `MagazineUtil/`, `VirtualizedProjectile.cs`,
  `ProjectilePrefab.cs`, `Harmony/`); client half in `ClientSource/VirtualizedMagazine/`
- Companion: the loading machine is documented in [AmmoLoader.md](AmmoLoader.md)

## Overview

It collapses "which rounds are in this magazine" from a pile of physical rounds into **a stack of identifiers**:

- The magazine item itself is a capacity-1 `ItemContainer` that always spawns one `VCE_VirtualizedProjectile`
  (the real `VirtualizedProjectile` component), and every shot reuses it;
- Each round in the stack only stores the **ammo item identifier**; when firing, that ammo item's `<Projectile>` data is
  parsed onto the internal projectile (`ProjectilePrefab` parses each ammo type only once);
- `Item.Condition` is reused as the **current round count**, so `Item.MaxCondition` is the **magazine capacity**.

## Properties

| Category | Property Name | Property Type | Purpose | Supported Values | Default | Notes |
| --- | --- | --- | --- | --- | --- | --- |
| Ammo | `ProjectileIdentifiers` | List of identifiers | Rounds loaded at spawn | Ammo item identifiers | empty | The array order is **bottom to top**: the first element fires last |
| Ammo | `AllowedAmmoTags` | List of identifiers | Ammo tags that may be loaded | Item tags | empty | Empty means no restriction; matching uses the **ammo prefab's Tags** |
| Ammo | `TransferTimePerRound` | float | Base seconds per round for manual transfers into this magazine | Positive finite seconds | `1` | Applies to both magazine and ammo package donors |
| Ammo | `UseAsAmmoStorage` | bool | Whether the internal projectile is spawned externally | `true` / `false` | `false` | Maps to `AlwaysContainedItemsSpawned`; rarely needs changing |
| Save | `LoadedAmmoIdentifiersArray` | Identifier array | Currently loaded rounds (save data) | - | empty | Serialized **bottom-first** (the opposite of the runtime stack) |

- **Capacity**: `MaxSize => (int)Item.MaxCondition`. The item's `health` / `maxcondition` must be greater than 0,
  otherwise nothing can be loaded.
- **Compatibility**: the ammo identifier must resolve to an `ItemPrefab` with a `<Projectile>` element, and `AllowedAmmoTags` must be empty or that
  prefab must carry at least one of the tags.

## Runtime API

| Member | Type | Description |
| --- | --- | --- |
| `LoadedAmmoIdentifiers` | `Stack<Identifier>` | **Top of stack = next round** (`Use` does `TryPop`, `TopIdentifier` does `Peek`) |
| `LoadedAmmoIdentifiersArray` | `Identifier[]` | Save view, bottom-to-top; assignment replaces the entire stack |
| `LoadedCount` / `MaxSize` | int | Loaded rounds / capacity |
| `RoundsVersion` | uint | Incremented whenever the round list may have changed; used for cheap change detection |
| `TopIdentifier` | `Identifier` | Top round (the one about to fire) |
| `AllowedAmmoTags` | `ImmutableHashSet<Identifier>` | Allowed ammo tags |
| `LoadAmmoArray(ref List<Identifier>)` | method | `Push`es in list order (first element becomes the stack bottom); rejected rounds stay in the list |
| `PushAmmoArray(ref List<Identifier>)` | method | Alias of `LoadAmmoArray` |
| `UnLoadAmmoArray(out List<Identifier>)` | method | Clears the stack and returns the rounds (bottom-to-top) |
| `ReLoadAmmoArray(ref in, out ejected)` | method | Unload then load |
| `IsAmmoCompatible(Identifier)` | method | Compatibility check |
| `UpdateAmmoData(Item?)` | method | Syncs `Condition`, bumps `RoundsVersion`, parses the top round, refreshes item tags |
| `Use(float, Character?)` | override | Pops the top round and syncs |
| `Combine(Item, Character)` | override | Merges rounds with another magazine (see below) |

## Automatic tags

The component adds these tags to the **item instance** both in its constructor and in `OnItemLoaded`:

- `VCE_VirtualizedMagazine` (this component)
- `VCE_VirtualizedAmmoStorage` (when the item has a `<VirtualizedAmmoStorage>`)

`VirtualizedTags.ApplyPrefabTags()` then adds the same tags to the **prefab** during `OnContentLoaded` and copies them to
variants via `VariantOf`. Reason: runtime container filtering reads instance tags, while prefab-only pre-checks (for
example the sub-editor drag check) read `Prefab.Tags` - both sides must have them.

## Combining and stacking

- Magazines of the same prefab and quality follow vanilla stack limits. Full magazines stack with full magazines,
  and empty magazines stack with empty magazines. Partially loaded magazines occupy separate slots, even when
  they have the same round count. Each stacked magazine keeps its own rounds and firing order.
- Dragging a magazine containing compatible rounds or a compatible `VirtualizedAmmoStorage` package onto an empty
  or partially loaded magazine starts a timed transfer.
  `Combine` returns true when the drag is handled. The server or single-player game commits the first round after
  one complete interval. Compatible rounds move bottom-first, preserving the order of any remaining rounds.
- At the start of a manual transfer, VCE reads the receiving magazine's `TransferTimePerRound` and the operator's
  Weapons skill. The interval in simulation seconds is `TransferTimePerRound / (1 + skill / 100)`.
  A missing operator or a negative skill uses level 0. Bonuses above 100 still apply.
- Moving either item to a different inventory or changing a magazine's contents externally cancels the remaining
  work. Dragging the receiving magazine back onto the donor cancels the transfer and keeps all rounds already
  moved. Drag again to start a transfer in the opposite direction. Repeating the original drag leaves the timer
  running. Saving records only completed rounds.
  The stationary `AmmoLoader` still applies a whole request immediately.

| Weapons skill | Seconds per round at `TransferTimePerRound="1"` | Seconds per round at `TransferTimePerRound="0.6"` |
| --- | --- | --- |
| 0 | 1.000 | 0.600 |
| 50 | 0.667 | 0.400 |
| 100 | 0.500 | 0.300 |
| 150 | 0.400 | 0.240 |

- Never put `canBeCombined="true"` on the `<Holdable>` of a prefab that has this component: vanilla would merge
  `Condition` on top of the round transfer.

## Internal projectile

- The internal container is fixed: `SpawnWithId="VCE_VirtualizedProjectile"`, capacity 1,
  `<Containable items="VCE_VirtualizedProjectile" />`, hidden, not selectable, indicator style `bullet`.
- The content package must therefore provide a prefab with identifier `VCE_VirtualizedProjectile` that carries a
  `<VirtualizedProjectile>` component, otherwise the magazine cannot fire.
- `VirtualizedProjectile` forces `Hitscan = true` and `RemoveOnHit = false`; every other value comes from the **ammo
  item's** `<Projectile>` element: `hitscancount`, `maxtargetstohit`, `spread`, `staticspread`, `friendlyfire`,
  `damagedoors`, `damageuser`, `gothroughlighttargets`, `lighttargetmassthreshold`, plus `<Attack>`,
  `<StatusEffect>` and `<ParticleEmitter>`.
- Visuals: the client plays tracers at the shot trajectory and impact effects at hit positions; particle emitters use
  `prefab.Properties.UseTracerPoints` (default `true`) for tracer points.

## Network sync

- The server sends a bottom-first snapshot on initialization and after loading or rearranging rounds.
  Pages carry up to 128 prefab IDs. The client installs the snapshot when all pages of that revision are present.
- The client updates the magazine's `Condition` from the confirmed round count, including when a transfer
  stops after a single round and vanilla skips the corresponding item status update.
- Consecutive shots share a 12-byte cumulative update containing the current revision, the bitwise complement
  of the remaining count, and the revision of the last full change. A client with a confirmed revision in that
  range trims the top of its stack. It can also restore locally predicted rounds from the confirmed order.
- A missing baseline or incomplete snapshot triggers a delayed, rate-limited request for the current full state.
  Replayed pages and deltas are safe to receive again. Mods editing the public stack directly must call
  `UpdateAmmoData()` after the edit.
- A new client can read the previous paged protocol. An old client ignores the negative count and misses live
  shot updates from a new server. Upgrade both peers for multiplayer with the new server.
- Shooting itself goes through `VirtualShotNetwork` (`VirtualShotTrace` / `VirtualShotImpact`): clients and host each
  play the effects.

## Companion components

### `<VirtualizedMagazineFactory>`

| Property | Type | Default | Description |
| --- | --- | --- | --- |
| `SpawnImmediately` | bool | `true` | Manufacture on the first update. Set to false to manufacture on use |
| `RemoveAfterSpawn` | bool | `true` | Remove the factory after manufacturing |
| `<MagazineData MagazineID="" MagazinePrefabID="" Amount="1"/>` | subelement | - | Spawns `Amount` copies of `MagazineID` loaded from `MagazinePrefabID` |

### `<VirtualizedMagazineLoader>`

| Property | Type | Default | Description |
| --- | --- | --- | --- |
| `DefaultLoadAmount` | int | `1` | Maximum rounds per timed operation (property `PushAmount`) |
| `LoadTime` | float | `0.5` | Fixed seconds per operation, independent of Weapons skill and batch size |

Place an ammo package with `<VirtualizedAmmoStorage>` in slot 0 and a magazine in slot 1. The portable loader
waits for `LoadTime`, then moves the whole batch at once, limited by the requested `PushAmount`, available rounds
and free magazine capacity. Changing either slot, moving the device to a different inventory or breaking it
before completion cancels the operation without consuming ammunition. `LoadStatic` uses the same fixed delay.
Both `LoadTime` and `TransferTimePerRound` fall back to their defaults for nonpositive or nonfinite values.

For example, this loader takes 1.5 seconds to load up to 10 rounds in one operation.

```xml
<VirtualizedMagazineLoader DefaultLoadAmount="10" LoadTime="1.5" />
```

### `<VirtualizedAmmoStorage>`

| Property | Type | Default | Description |
| --- | --- | --- | --- |
| `ProjectileIdentifier` | identifier | empty | The ammo this package represents |

Capacity = `Item.MaxCondition`; `Condition` is the remaining round count. The loading machine consumes it as an "ammo
package".

## `<MagazinePrefab>` data file

Register it from the content package with `<MagazinePrefab file="%ModDir%/.Test/MagazinePrefabs.xml" />`.

```xml
<MagazinePrefabs>
  <MagazinePrefab identifier="TEST" name="Test Preset" AutoRepeat="true">
    <StartAmmoGroup>   <!-- Top of the magazine: fires first -->
      <AmmoGroup ProjectileIdentifier="shotgunshell" amount="5" />
    </StartAmmoGroup>
    <MainAmmoGroup>    <!-- Middle: repeated to fill the remaining space when AutoRepeat is on -->
      <AmmoGroup ProjectileIdentifier="assaultrifleround" amount="5" />
    </MainAmmoGroup>
    <EndAmmoGroup>     <!-- Bottom of the magazine: fires last -->
      <AmmoGroup ProjectileIdentifier="shotgunshellblunt" amount="5" />
    </EndAmmoGroup>
  </MagazinePrefab>
</MagazinePrefabs>
```

- `MainAmmoGroup` has the alias `AmmoGroup`.
- `identifier` is required and must be unique among `MagazinePrefab.Prefabs`; `name` is the display name (defaults to the
  identifier).
- Within a group, rounds fire in **document order**; `amount` repeats that template a number of times.
- `AutoRepeat="true"` (default): loading repeats the main section until the remaining space is filled; `false` loads it
  once.
- When capacity is insufficient, the End section is kept first, then the Start section, and only then Main fills the rest.
- These prefabs are both content-package presets and the storage format of the loader's custom presets.

## Example

```xml
<Item identifier="sample_magazine" health="30" maxstacksize="8"
      tags="smallitem,vcevirtualmagazine" ...>
  <Body width="28" height="40" density="25" />
  <VirtualizedMagazine AllowedAmmoTags="sampleammo" ProjectileIdentifiers="sample_round" TransferTimePerRound="0.6" />
  <Holdable slots="Any,RightHand,LeftHand" ... />
</Item>
```

## Notes

- `health` / `maxcondition` **is** the magazine capacity: change it there, not through a `capacity` attribute.
- `ProjectileIdentifiers` is **bottom-to-top**, the opposite of "top row = fires first" in the UI.
- `AllowedAmmoTags` matches the ammo prefab's tags; an item with the tag but no `<Projectile>` can neither be loaded nor
  fired.
- The save field `LoadedAmmoIdentifiersArray` and the runtime `LoadedAmmoIdentifiers` run in opposite directions; mixing
  them reverses the firing order.

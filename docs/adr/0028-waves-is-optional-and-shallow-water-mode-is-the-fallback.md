---
status: accepted; supersedes the "Waves is required" parts of ADR 0001, 0010 and 0011; amended by ADR 0029 (walkable deep water)
---

# Waves is optional, and shallow-water mode is the fallback

Decided on 2026-12-08 with the author (spec `.scratch/waves-optional/spec.md`).

Spearfishing no longer requires RimWorld: Waves. When **Waves swimming** is available (Waves 1.3.3 or later loaded, its API bound, its swimming setting on), everything works as before. When it isn't, the mod runs in **shallow-water mode**: colonists fish the water vanilla already lets them walk into, wading rather than swimming. The mode is read live from the bridge, so flipping Waves' swimming setting mid-game switches modes without a reload.

## What changes from the earlier decisions

- **ADR 0001 (depend on Waves).** Waves is a soft dependency. `About.xml` lists it in `loadAfter`, not `modDependencies`. The "own swimming system" option stays rejected: shallow-water mode adds no swimming, stamina, cold or drowning of its own, only wading in water vanilla already allows.
- **ADR 0010 (fishing water follows Waves' swimmable water).** The terrain list is now always larger: ocean, deep lake, chest-deep river, shallow lake (`WaterShallow`) and shallow river (`WaterMovingShallow`), with or without Waves, so a water body's shape and saved stock never depend on the mode. The swim test is the part that depends on the mode. With Waves swimming it is Waves' swim-cell test, so shallow lake and river stay refused as wading water. In shallow-water mode `IsSwimmableFishingWater` asks whether the cell is fishing water, not under a natural roof and passable, which keeps out deep ocean and deep lake; the zone tool refuses those as "too deep to wade without Waves". Callers still ask the one bridge question.
- **ADR 0011 (require Waves 1.3).** The bridge still reaches Waves through reflection and its API 2, but a missing Waves is a supported setup: with Waves not loaded the bridge looks up nothing and logs nothing. Waves loaded but too old still logs the one "Waves API" warning.

## Consequences

- Without Waves swimming: no Rest drain, chill, keep-afloat or sharks (no deep ocean); fins give swim speed only; buoys give stringer capacity only; soft surf is off, and reef and kelp past the map edge carry on.
- The `Waves_SwimStamina` and `Waves_WaterInsulation` stat offsets on fins and wetsuits live in `Patches/Waves_GearStats.xml`, wrapped in a `PatchOperationFindMod` for Waves, so the defs name no Waves stat without it.
- A save made with Waves loads without it: zone cells on deep water stay painted and go unused, and return when Waves does.
- A Waves update that breaks a hook still turns off only the feature that depends on it, as ADR 0011 says. The difference is that a missing swim-cell or swimming-setting lookup now means shallow-water mode, not no spearfishing.

## Considered Options

- Keep Waves required: simplest, but a player without Waves cannot use the mod, and a player who turns Waves' swimming off gets a mod that loads and does nothing.
- Make deep water passable without Waves: out of scope, and it would duplicate Waves' pathing and region patches (ADR 0001).
- A terrain list that grows only in shallow-water mode: the fish stock's water bodies would change shape when the mode flips, and saved stock would stop matching.

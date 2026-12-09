---
status: accepted; amends ADR 0028
---

# Walkable deep water is fishable and has sharks, and spearguns fire in deep water

Decided on 2026-12-08 with the author (spec `.scratch/no-more-waterwalking/spec.md`).

ADR 0028 assumed deep ocean and deep lake stay impassable without Waves. No More Waterwalking (`satpyn.deepswimming`) makes them `Standable`. In shallow-water mode Spearfishing fishes any passable fishing water, and it keeps doing that: the bridge reads `TerrainDef.passability`, never which mod is loaded, so any mod that makes deep water walkable gets the same result.

## Decisions

- **Deep water a colonist can walk into is fishing water**, without Waves swimming too. This needs no code; only the settings line that says deep water needs Waves changes when deep water is passable.
- **Sharks follow reachable deep ocean, not Waves swimming.** Shark water is `WaterOceanDeep` where the bridge's swim test passes. With Waves swimming that is unchanged. Keep-afloat, Rest drain and chill still need Waves swimming.
- **Spearguns are exempt from No More Waterwalking's deep-water ranged block.** The exemption patches the game's `Verb` and `VerbTracker` methods only while that mod is active, ordered around its patches, and never references or unpatches its code.
- **Waves with No More Waterwalking is unsupported.** Waves calls water deep by `passability == Impassable`, so that mod turns off Waves' deep-water rules. Spearfishing does nothing for the pairing beyond the speargun exemption.

## Considered Options

- Keep deep water refused without Waves even when it is walkable: consistent with ADR 0028, but colonists could stand in water the zone tool calls too deep to wade.
- Allow deep water without sharks: no code, but deep ocean would be safer without Waves than with it.
- Leave spearguns blocked: respects No More Waterwalking's design, but the weapon built for water would be the one that can't fire there. The author chose the exemption.
- Support Waves with No More Waterwalking: fixes would sit on top of two mods that already disagree about deep water.

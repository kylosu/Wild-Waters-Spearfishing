---
status: accepted
---

# Seagrass is broad and weaker per cell

Decided on 2026-12-08 with the author (mod-ideas issue kylosu/mod-ideas#29, grilling session).

Kelp stops on maps averaging 22°C, so warm coasts had reef and nothing else. Seagrass is their floor. Until now every floor that isn't bare was equally dense (`FloorRules.DenseFloorFactor`), and regrowth rose with the water's reef share, tuned around a typical share of 28% (`FishStockRules.TypicalReefShare`). Seagrass is the first floor between bare and dense.

## Decisions

- **Seagrass is its own floor**, a new saved `FloorMark` value, not a third kelp look.
- **Broad meadows, weaker per cell.** Meadows run from near the beach and thin out a short way past the shallows, about 12 cells out, with reef taking priority where they meet. A dive over seagrass gets half reef's catch bonus, and a seagrass cell counts half a reef cell toward regrowth. A warm shore with twice the area of a cool shore's reef and kelp then gets about the same benefit.
- **Divers rank floors:** reef and kelp first, then seagrass, then bare.
- **The nursery grows it cheaper and faster than reef** (about half the steel and days per frame, tuned in the spec), so a seagrass starter covers ground and isn't a weaker copy of reef.
- Kelp is unchanged: it stops at 22°C, and cooler maps get no seagrass.

## Considered Options

- Seagrass as dense as kelp, in patches: simplest, but warm maps could outfish cold ones once meadows fill the shallows.
- Weaker on catches only: broad meadows would still speed up warm-water regrowth a lot.
- Weaker on regrowth only: every shallow cell would stay prime fishing.
- Same nursery cost as reef: a weaker floor at the same price is a trap while reef is always on offer.
- No seagrass in the nursery: simpler, but warm-map players couldn't grow their own climate's floor, unlike kelp.

## Consequences

Meadows are placed when the map is made, so changing their size later only affects new maps. The catch and regrowth weights are numbers in `FloorRules` and the model, and can be tuned freely.

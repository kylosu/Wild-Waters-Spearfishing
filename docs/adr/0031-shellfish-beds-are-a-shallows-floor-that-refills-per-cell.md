# Shellfish beds are a shallows floor that refills per cell

Shellfish beds are their own sea floor, `FloorMark.ShellBed` (5), placed on the bare cells of the coastal shallows, 1 to 4 cells from the beach, after reef and seagrass have been placed, never displacing either. Each bed cell is either full or picked. Gathering a full cell takes its shellfish and starts a refill timer; when the timer runs out the cell is full again, like a wild plant regrowing. Beds have no shared count, no capacity and no depletion, and gathering never touches the fish stock. Like the fish stock (ADR 0002), the harvest is not drawn sea life.

Reef and seagrass start 2 cells out, so the shallows they leave bare are only one row wide; beds instead fill whatever bare floor remains across the first four cells. That balances warm coasts against cool ones: seagrass covers much of the band on warm coasts, leaving fewer beds, while cool coasts, where kelp starts 6 cells out, have bare shallows and more beds. For catches and regrowth a bed cell counts as bare floor: beds feed handlers directly and don't also help the fish.

We chose the shallows because most of that band is otherwise sand, and because a pawn can wade there, so beds also work in shallow-water mode without Waves (ADR 0028). We chose a per-cell refill so that what the player sees is what they can gather: a picked cell looks bare, and there is no second stock for fish stock management to balance.

Gathering is a job under vanilla's Handling work type. Like milking and shearing, it uses the Animals skill through `AnimalGatherYield` and `AnimalGatherSpeed`. It yields `Spearfishing_RawFish`, with or without Odyssey, and never takes from Odyssey's fish population. The Spearfishing work type is tagged `Violent`, so putting gathering there would have shut out pacifists. Handling isn't violent, and it already means taking food from live animals.

## Consequences

- Handlers gather, not divers. In a busy colony, beds may wait behind taming and training.
- Gathering is plain work. It gives no recreation (ADR 0006's exception stays with dives), and snorkelers never gather. Odyssey's fishing precept doesn't block it, as it doesn't block milking.
- Handlers gather only bed cells the player has marked to gather, and the mark stays after gathering, unlike vanilla's one-off harvest. Marked cells are gathered again each time they refill, and unmarked beds along a long coast never send a handler far away.
- With Odyssey, beds still give the mod's own raw fish, never an Odyssey species, so gathering never lands tuna. The raw fish description must cover shellfish too.
- The reef grid holds one floor per cell, so a bed cell is never reef, kelp or seagrass. Map generation places beds last, into bare cells only, so reef and seagrass tuning are unchanged.
- Each bed cell needs a saved picked state and a refill time, alongside the reef grid and not in it, because `FloorMark` values are never renumbered or overloaded.
- Over-gathering costs only time. A bed can't be fished out.
- Bed size, like reef, kelp and seagrass, is fixed when a map is made. The reef nursery doesn't grow beds and urchins don't graze them, so beds work the same whether fish stock management (ADR 0015) is on or off.
- Beds have two looks: dense when full, and sparse with empty shells when picked. With Endless Horizon, beds carry past the map edge in the full look only, as one more edge floor layer.

## Considered Options

- A second grid over any floor, so a bed can sit on reef or seagrass. This is more realistic, but it costs a second saved grid, a second overlay and more edge work.
- Beds anywhere in the coastal ocean, deep water included. Without Waves most of them would be out of reach, and they would compete with reef for the same cells.
- One shellfish stock per body of water, run on the fish stock model. That is a second capacity, depletion and regrowth to balance and explain, for food lying in plain view.
- Giving beds the first 1–3 cells on every map and moving reef and seagrass out to 4. Every coast would get the same beds, but this changes reef and seagrass placement, and warm maps would keep their seagrass lead.
- Beds counting as seagrass for catches and regrowth. They would pay twice, and add to warm maps' lead.
- Gathering under Spearfishing work, or under Growing with the Plants skill. Spearfishing work shuts out pacifists. Plants is vanilla's skill for picking crops, not for gathering from animals.
- Odyssey's species for the water. Shellfish beds would give finfish, and taking from Odyssey's population would break the rule that beds stay apart from the fish stock.
- Drawing from the fish stock. That ties shore gathering to diving balance, and a spear-free job would empty the divers' water.

# Soft surf and the edge keep separate breakers

Decided on 2026-12-05, from the architecture review (`.scratch/architecture-deepening/spec.md`). Keeps ADR 0018 and ADR 0024 as they are.

`SoftSurf.Guard` (`Source/Visuals/SoftSurf.cs`) and `HorizonBridge.Guard` (`Source/Horizon/HorizonBridge.cs`) have the same signature and about 13 lines of the same try, catch, `onFail` and trip. We keep them as two methods. We don't merge them into one shared breaker.

- **The trips mean different things.** Soft surf's trip restores Waves' own surf, marks soft surf unapplied and shows the player a message. The edge's trip queues `HorizonEdge.Notify_Tripped`, asks Endless Horizon to refresh, and shows no message. The re-entrancy handling lives in `HorizonEdge`: `EdgeChanged` is raised from the next draw stage. Nothing beyond the try and catch is shared.
- **A shared breaker would be shallow.** Its interface would be owner, step, reason, `onFail` and a trip callback, which is nearly the whole implementation. A reader would need a third file to learn what a trip does.
- **The rule that matters is already in one place.** Which breaker owns an error depends on where the code runs: on the map, on an edge strip, or in a map layer that reads the edge. `SoftSurfStep` makes that choice for the surf layers, and `HorizonBridge.AskFromMap` names it for map layers that read the edge (AGENTS.md, "The breaker").

Revisit this if a third feature needs a breaker with the same trip-once shape, or if the two trips come to share more than the catch.

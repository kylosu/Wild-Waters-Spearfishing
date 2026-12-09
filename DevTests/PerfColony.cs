using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using RimWorld;
using RimWorld.Planet;
using RimWorldDevTests;
using Verse;
using Verse.AI;

namespace Spearfishing.DevTests;

// The colony the shared perf batch measures (ModHarness.PerfSetup): a second player home on a seeded coastal tile, with a
// 300x300 map from the game's own generator, reef and kelp included, made the current map. Two variants on the same map, so
// before/after compare like for like:
// - empty (SPEAR_PERF_EMPTY=1): the coast with nothing of the mod's in use: no zones, no divers, no dive gear.
// - heavy (default): four zones 6 to 10 cells off shore and six divers with pole spears, wooden fins and wooden buoys, already
//   on their dive trips when the measurement starts.
// The setup follows spearfishing-performance's, kept apart so that batch's history is untouched. Waves' test temperature pins
// the sea warm through the measurement; ModHarness.OnBatchEnd clears it.
internal static class PerfColony
{
    private const int GeneratedSize = 300, Zones = 4, ZoneRadius = 6, MinOffShore = 6, MaxOffShore = 10, StartLimit = 5000;
    private const float WarmSea = 20f;
    private static readonly int[] DiversPerZone = { 2, 2, 1, 1 };

    public static bool Empty => Environment.GetEnvironmentVariable("SPEAR_PERF_EMPTY") == "1"; // not translated

    private static FieldInfo TestTemperature => AccessTools.Field("RimWorldWaves.Swimming:TestTemperature"); // not translated

    private static bool setTemperature;

    // Clears the test temperature this setup set, after the perf batch has measured. Other batches set and clear their own.
    public static void ClearTemperature()
    {
        if (!setTemperature) return;
        setTemperature = false;
        TestTemperature?.SetValue(null, null);
    }

    public static IEnumerable<Wait> Build(BatchContext ctx)
    {
        PlanetTile tile;
        Rand.PushState(Find.World.info.Seed);
        try
        {
            tile = TileFinder.RandomSettlementTileFor(Faction.OfPlayer, true, t => Find.World.CoastDirectionAt(t).IsValid &&
                Find.WorldGrid[t].PrimaryBiome == BiomeDefOf.TemperateForest);
            if (!tile.Valid) tile = TileFinder.RandomSettlementTileFor(Faction.OfPlayer, true, t => Find.World.CoastDirectionAt(t).IsValid);
        }
        finally
        {
            Rand.PopState();
        }
        if (!tile.Valid) throw new SetupException("no coastal tile for a new settlement in the seeded world");
        SettleUtility.AddNewHome(tile, Faction.OfPlayer);
        var map = GetOrGenerateMapUtility.GetOrGenerateMap(tile, new IntVec3(GeneratedSize, 1, GeneratedSize), null);
        Current.Game.CurrentMap = map;
        ctx.Setup($"Perf colony ({(Empty ? "empty" : "heavy")}): settled a second player home on coastal tile {(int)tile} " +
                  $"({Find.WorldGrid[tile].PrimaryBiome.defName}), {map.Size.x}x{map.Size.z} map with {MapComponent_FishStock.Of(map).ReefCellCount} reef " +
                  $"and {MapComponent_FishStock.Of(map).KelpCellCount} kelp cells, now the current map");
        // Waves builds its shore field when the map is drawn; shallow sea is swimmable only after that.
        yield return Wait.Frames(10);

        // Swim distance off shore, by 4-way steps through swimmable sea from dry standable land, and the shore cell it came from.
        var indices = map.cellIndices;
        var offShore = new int[indices.NumGridCells];
        var from = new IntVec3[indices.NumGridCells];
        var queue = new Queue<IntVec3>();
        bool Swim(IntVec3 c) => c.InBounds(map) && WavesBridge.IsSwimmableSea(map, c);
        bool Wet(IntVec3 c) => c.InBounds(map) && (Swim(c) || (c.GetTerrain(map).IsWater && c.Walkable(map)));
        foreach (var c in map.AllCells)
        {
            if (!c.Standable(map) || c.GetTerrain(map).IsWater || c.Fogged(map)) continue;
            foreach (var d in GenAdj.CardinalDirections)
            {
                var n = c + d;
                if (!Wet(n) || offShore[indices.CellToIndex(n)] != 0) continue;
                offShore[indices.CellToIndex(n)] = 1;
                from[indices.CellToIndex(n)] = c;
                queue.Enqueue(n);
            }
        }
        while (queue.Count > 0)
        {
            var c = queue.Dequeue();
            int next = offShore[indices.CellToIndex(c)] + 1;
            if (next > MaxOffShore + ZoneRadius) continue;
            foreach (var d in GenAdj.CardinalDirections)
            {
                var n = c + d;
                if (!Wet(n) || offShore[indices.CellToIndex(n)] != 0) continue;
                offShore[indices.CellToIndex(n)] = next;
                from[indices.CellToIndex(n)] = from[indices.CellToIndex(c)];
                queue.Enqueue(n);
            }
        }
        var inner = CellRect.WholeMap(map).ContractedBy(ZoneRadius + 3);
        var candidates = inner.Cells.Where(c => Swim(c) && offShore[indices.CellToIndex(c)] is >= MinOffShore and <= MaxOffShore).ToList();
        var anchors = new List<IntVec3>();
        if (candidates.Count > 0) anchors.Add(candidates.OrderBy(c => c.DistanceToSquared(map.Center)).First());
        while (anchors.Count < Zones && candidates.Count > 0)
        {
            var best = candidates.OrderByDescending(c => anchors.Min(a => a.DistanceToSquared(c))).First();
            if (anchors.Min(a => a.DistanceTo(best)) < ZoneRadius * 3) break;
            anchors.Add(best);
        }
        if (anchors.Count == 0) throw new SetupException("no swimmable sea 6 to 10 cells off shore");
        TestCamera.Area(map, CellRect.CenteredOn(anchors[0], ZoneRadius + MaxOffShore + 4).ClipInsideMap(map));
        TestTemperature?.SetValue(null, WarmSea);
        setTemperature = TestTemperature != null;
        ctx.Setup($"Developer set Waves' test temperature (the sea) to {WarmSea:0.#} C; camera on the coast at {anchors[0]}");
        if (Empty) yield break;

        var zones = new List<Zone_Spearfishing>();
        foreach (var anchor in anchors)
        {
            var cells = GenRadial.RadialCellsAround(anchor, ZoneRadius, true).Where(c => Swim(c) && offShore[indices.CellToIndex(c)] >= 2).ToList();
            Find.Selector.ClearSelection();
            new Designator_ZoneAdd_Spearfishing().DesignateMultiCell(cells);
            if (map.zoneManager.ZoneAt(anchor) is Zone_Spearfishing z && !zones.Contains(z)) zones.Add(z);
        }

        var divers = new List<Pawn>();
        var fins = Kit.Def("Spearfishing_WoodenFins");
        var buoy = Kit.Def("Spearfishing_WoodenBuoy");
        for (int i = 0; i < anchors.Count && i < DiversPerZone.Length; i++)
        {
            var shore = from[indices.CellToIndex(anchors[i])];
            var spots = GenRadial.RadialCellsAround(shore, 3, true).Where(c => c.InBounds(map) && c.Standable(map) && !c.GetTerrain(map).IsWater && c.GetFirstPawn(map) == null).ToList();
            for (int k = 0; k < DiversPerZone[i] && k < spots.Count; k++)
            {
                var pawn = Kit.Worker(ctx, spots[k], SpearfishingDefOf.Spearfishing, SkillDefOf.Melee);
                pawn.equipment.DestroyAllEquipment();
                var spear = (ThingWithComps)ThingMaker.MakeThing(SpearfishingDefOf.Spearfishing_PoleSpear);
                spear.TryGetComp<CompQuality>()?.SetQuality(QualityCategory.Normal, ArtGenerationContext.Colony);
                pawn.equipment.AddEquipment(spear);
                pawn.apparel.Wear((Apparel)ThingMaker.MakeThing(fins), dropReplacedApparel: false, locked: true);
                pawn.apparel.Wear((Apparel)ThingMaker.MakeThing(buoy), dropReplacedApparel: false, locked: true);
                pawn.workSettings.SetPriority(SpearfishingDefOf.Spearfishing, 1);
                divers.Add(pawn);
            }
        }
        ctx.Setup($"Developer painted {zones.Count} spearfishing zones ({string.Join(", ", zones.Select(z => z.Cells.Count))} cells) and placed " +
                  $"{divers.Count} divers with pole spears, wooden fins and wooden buoys on the nearest shore, Spearfishing work on");

        var keepRested = Kit.All(divers.Select(Kit.KeepRested).ToArray());
        int OnTrip() => divers.Count(p => p.jobs.curDriver is JobDriver_DiveTrip);
        var started = Wait.Until(() => OnTrip() >= divers.Count - 1, StartLimit, keepRested);
        yield return started;
        keepRested();
        ctx.Setup($"{OnTrip()} of {divers.Count} divers on dive trips when the measurement starts (start window timed out {started.TimedOut})");
    }
}

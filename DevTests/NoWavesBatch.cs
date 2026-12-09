using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using RimWorld;
using RimWorldDevTests;
using Verse;
using Verse.AI;

namespace Spearfishing.DevTests;

// Expected behaviour: spec .scratch/waves-optional, ticket 03. With only Harmony, Core and Spearfishing loaded the game starts
// with a clean log (no red errors, no Waves bridge warning, every Waves-backed feature off and silent) and Spearfishing runs
// in shallow-water mode: shallow ocean, chest-deep river, shallow lake and shallow river take zones, deep ocean and deep lake
// are refused as too deep to wade, a diver wades out and brings fish back, a colonist snorkels, fins raise move speed in the
// zone, wetsuits and buoys load and equip, and nothing drains Rest or chills. A zone that already holds deep cells (a save made
// with Waves) survives a save and reload with its cells, unused.
//
// Run with `--mods no-waves`; on any set that loads Waves every case skips as blocked. Mechanical setup: a cleared area with a
// land strip, then two columns each of shallow ocean, chest-deep river, shallow lake, shallow river, deep ocean and deep lake.
// The batch cannot load a save made under another mod set (the harness keeps one set per launch), so the save-removal case
// saves under no-waves a zone built the way Waves-era saves hold it; see the ticket's Comments.
public class NoWavesBatch : WavesFailureBatch
{
    private const string PackageId = "patrickschwarzer.waves";
    private const int Land = 4, Strip = 2;

    public override string Id => "spearfishing-no-waves";
    protected override string[] Simulated => Array.Empty<string>();
    protected override string ModSet => "no-waves";
    protected override string LoadCase => "spearfishing.no-waves-load";
    // Without Waves nothing is looked up, so every bridge feature is off and nothing is logged.
    protected override bool ExpectedOff(string feature) => true;
    protected override string WarningMustName => null;
    public override int SegmentCount => 2;
    public override IReadOnlyList<PlannedCase> Plan { get; } = new[]
    {
        new PlannedCase("spearfishing.no-waves-load", Levels.Mechanical),
        new PlannedCase("spearfishing.no-waves-settings-line", Levels.Mechanical),
        new PlannedCase("spearfishing.no-waves-zone", Levels.Mechanical),
        new PlannedCase("spearfishing.no-waves-limits-off", Levels.Mechanical),
        new PlannedCase("spearfishing.no-waves-trip", Levels.PlayerWorkflow),
        new PlannedCase("spearfishing.no-waves-snorkel", Levels.PlayerWorkflow),
        new PlannedCase("spearfishing.no-waves-fins-speed", Levels.Mechanical),
        new PlannedCase("spearfishing.no-waves-gear", Levels.Mechanical),
        new PlannedCase("spearfishing.no-waves-save-reload", Levels.Mechanical),
    };

    public override IEnumerable<Wait> Segment(int index, BatchContext ctx)
    {
        if (ModsConfig.IsActive(PackageId))
        {
            Kit.SkipRemaining(ctx, this, $"Waves is loaded (run with --mods {ModSet})", CoverageReasons.Blocked);
            yield break;
        }
        if (index == 1)
        {
            ReloadedZone(ctx);
            yield break;
        }
        var map = ctx.Map;
        if (!Loaded(ctx)) yield break;
        Kit.RemoveStartingColonists(ctx);

        // The mod settings page names the mode: its first line says only shallow water can be fished. Evidence is the still.
        var dialog = new Dialog_ModSettings(LoadedModManager.GetMod<SpearfishingMod>());
        Find.WindowStack.Add(dialog);
        yield return Wait.Frames(30);
        string shot = ReefBatch.Capture(MapScreenshot.RunDir(), "no-waves-settings-line");
        for (int i = 0; i < 300 && !(File.Exists(shot) && new FileInfo(shot).Length > 0); i++) yield return Wait.Frames(1);
        dialog.Close(doCloseSound: false);
        yield return Wait.Frames(2);
        string lineText = "Spearfishing_SettingShallowWaterMode".Translate().ToString();
        ctx.Begin("spearfishing.no-waves-settings-line")
            .Setup($"Developer opened the Spearfishing mod settings; screenshot: {shot}") // not translated
            .Expect("lineTranslated", true).Expect("screenshotWritten", true)
            .Observe("line", lineText).Observe("lineTranslated", lineText != "Spearfishing_SettingShallowWaterMode")
            .Observe("screenshotWritten", File.Exists(shot) && new FileInfo(shot).Length > 0)
            .Check(!WavesBridge.WavesSwimming && lineText != "Spearfishing_SettingShallowWaterMode" && File.Exists(shot) && new FileInfo(shot).Length > 0,
                "the shallow-water line has no text, Waves swimming is on, or the screenshot was not written");
        var area = Kit.Area(ctx, Land + Strip * 6, 10);
        var land = area.Cells.Where(c => c.x - area.minX < Land).ToList();
        var terrains = new[]
        {
            TerrainDefOf.WaterOceanShallow, TerrainDefOf.WaterMovingChestDeep, TerrainDefOf.WaterShallow, TerrainDefOf.WaterMovingShallow,
            TerrainDefOf.WaterOceanDeep, TerrainDefOf.WaterDeep,
        };
        // Water stays out of vanilla's no-zone band along the map edge, which zoning refuses and Kit.Area can reach.
        List<IntVec3> Strip_(int i) => area.Cells.Where(c => (c.x - area.minX - Land) / Strip == i && c.x - area.minX >= Land && !c.InNoZoneEdgeArea(map)).ToList();
        var strips = terrains.Select((t, i) => Strip_(i)).ToList();
        for (int i = 0; i < terrains.Length; i++)
            foreach (var c in strips[i]) map.terrainGrid.SetTerrain(c, terrains[i]);
        var wadeable = strips.Take(4).SelectMany(s => s).ToList();
        var deepOcean = strips[4];
        var deepLake = strips[5];
        ctx.Setup($"Developer painted {string.Join(", ", terrains.Select((t, i) => $"{strips[i].Count} of {t.defName}"))} beside {land.Count} land cells in {area}");
        yield return Wait.Frames(30);

        // Painting as a player would.
        var designator = new Designator_ZoneAdd_Spearfishing();
        var accepted = strips.Select(s => s.Count(c => designator.CanDesignateCell(c).Accepted)).ToList();
        string expectedReason = "Spearfishing_ZoneRefused_TooDeep".Translate().ToString();
        string oceanReason = designator.CanDesignateCell(deepOcean[0]).Reason ?? "", lakeReason = designator.CanDesignateCell(deepLake[0]).Reason ?? "";
        Find.Selector.ClearSelection();
        designator.DesignateMultiCell(wadeable.Concat(deepOcean).Concat(deepLake).ToList());
        var zones = map.zoneManager.AllZones.OfType<Zone_Spearfishing>().ToList();
        int zoneCells = zones.Sum(z => z.Cells.Count);
        bool deepInZone = zones.Any(z => z.Cells.Any(c => deepOcean.Contains(c) || deepLake.Contains(c)));
        ctx.Begin("spearfishing.no-waves-zone")
            .Expect("wadingWaterAccepted", string.Join("/", strips.Take(4).Select(s => s.Count))).Expect("deepAccepted", "0/0")
            .Expect("deepReason", expectedReason).Expect("zoneCells", wadeable.Count).Expect("deepCellsInZone", false)
            .Observe("wadingWaterAccepted", string.Join("/", accepted.Take(4))).Observe("deepAccepted", $"{accepted[4]}/{accepted[5]}")
            .Observe("deepOceanReason", oceanReason).Observe("deepLakeReason", lakeReason).Observe("zoneCells", zoneCells)
            .Observe("deepCellsInZone", deepInZone)
            .Check(accepted.Take(4).Zip(strips, (a, s) => a == s.Count).All(x => x) && accepted[4] == 0 && accepted[5] == 0 &&
                   oceanReason == expectedReason && lakeReason == expectedReason && zoneCells == wadeable.Count && !deepInZone,
                "shallow ocean, chest-deep river, shallow lake and shallow river did not all take a zone, or deep ocean or deep lake was not refused as too deep to wade");

        var diver = Diver(ctx, land.First(c => c.x == area.minX + 2 && c.z == area.minZ + 2));
        ctx.Begin("spearfishing.no-waves-limits-off").Subject(diver)
            .Expect("swimLimitsOn", false).Expect("stayAfloatOn", false).Expect("deepSwimCell", false).Expect("restDrain", 0).Expect("chill", 0)
            .Expect("sharkWater", false).Expect("bridgeKnowsSwimming", false)
            .Observe("swimLimitsOn", WavesBridge.SwimLimitsOn).Observe("stayAfloatOn", WavesBridge.StayAfloatOn)
            .Observe("deepSwimCell", WavesBridge.IsDeepSwimCell(map, deepOcean[0]))
            .Observe("restDrain", WavesBridge.DeepWaterRestDrainPerTick(diver)).Observe("chill", WavesBridge.WaterChillPerTick(diver))
            .Observe("sharkWater", SharkEncounter.IsSharkWater(map, deepOcean[0])).Observe("bridgeKnowsSwimming", WavesBridge.WavesSwimming)
            .Check(!WavesBridge.SwimLimitsOn && !WavesBridge.StayAfloatOn && !WavesBridge.IsDeepSwimCell(map, deepOcean[0]) &&
                   WavesBridge.DeepWaterRestDrainPerTick(diver) == 0f && WavesBridge.WaterChillPerTick(diver) == 0f &&
                   !SharkEncounter.IsSharkWater(map, deepOcean[0]) && !WavesBridge.WavesSwimming,
                "without Waves something still drained Rest, chilled, kept afloat, rolled a shark or reported swimming");

        // A trip: the diver wades into the zone, dives and brings fish ashore.
        diver.workSettings.SetPriority(SpearfishingDefOf.Spearfishing, 1);
        int fishBefore = Kit.CountOnMap(map, SpearfishingDefOf.Spearfishing_RawFish);
        bool tripSeen = false, wadedIn = false;
        var spot = new SpotLookWatch();
        void Watch()
        {
            if (diver.jobs.curDriver is JobDriver_DiveTrip) tripSeen = true;
            if (tripSeen && diver.Spawned && diver.Position.GetTerrain(map).IsWater) wadedIn = true;
            spot.Watch(diver);
        }
        var trip = Wait.Until(() => tripSeen && diver.jobs.curDriver is not JobDriver_DiveTrip && Kit.CountOnMap(map, SpearfishingDefOf.Spearfishing_RawFish) > fishBefore,
            30000, Kit.All(Kit.KeepRested(diver), Watch));
        trip.While(() => diver.Dead || diver.Downed ? $"the diver was {(diver.Dead ? "killed" : "downed")}" : null);
        // Waves-optional ticket 05, round 2: stills of the wading diver, surfaced at the spot and diving.
        var stills = new List<string>();
        foreach (var w in DiveStills.Take(diver, "dive-no-waves", stills, Kit.All(Kit.KeepRested(diver), Watch))) yield return w;
        yield return trip;
        diver.workSettings.SetPriority(SpearfishingDefOf.Spearfishing, 0);
        int fish = Kit.CountOnMap(map, SpearfishingDefOf.Spearfishing_RawFish) - fishBefore;
        ctx.Begin("spearfishing.no-waves-trip").Subject(diver)
            .Expect("tripTaken", true).Expect("wadedIn", true).Expect("fishCaught", "> 0")
            .Observe("tripTaken", tripSeen).Observe("wadedIn", wadedIn).Observe("fishCaught", fish).Observe("tripEnded", !trip.TimedOut)
            .Expect("looks", "wading normal near shore, swimming past the shore rule, at the spot swimming and face down, shallow shadow full size").Observe("looks", spot.Summary).Observe("stills", stills.Count)
            .Check(tripSeen && wadedIn && fish > 0 && !trip.TimedOut && spot.Holds, "no diver waded out and brought fish back without Waves");

        // Snorkeling.
        var snorkeler = Kit.Worker(ctx, land.First(c => c.x == area.minX + 2 && c.z == area.maxZ - 2), WorkTypeDefOf.Cleaning);
        snorkeler.workSettings.SetPriority(WorkTypeDefOf.Cleaning, 0);
        snorkeler.equipment.DestroyAllEquipment();
        snorkeler.inventory.DestroyAll();
        for (int h = 0; h < 24; h++) snorkeler.timetable.SetAssignment(h, TimeAssignmentDefOf.Joy);
        foreach (var kind in DefDatabase<JoyKindDef>.AllDefsListForReading.Where(k => k != SpearfishingDefOf.Spearfishing_Swimming))
            snorkeler.needs.joy.tolerances.Notify_JoyGained(1f, kind);
        snorkeler.needs.joy.CurLevel = 0.35f;
        ctx.Setup($"Developer set {snorkeler.LabelShort}'s work off, removed their weapon and inventory, set every hour to recreation, made them bored of the other recreation types and set recreation to 0.35");
        bool snorkeling = false, inWater = false;
        var jobsSeen = new SortedSet<string>();
        var swim = Wait.Until(() => snorkeling && inWater, 6000, Kit.All(Kit.KeepRested(snorkeler), () =>
        {
            jobsSeen.Add(snorkeler.CurJobDef?.defName ?? "none");
            if (snorkeler.jobs.curDriver is JobDriver_Snorkel) snorkeling = true;
            if (snorkeling && snorkeler.Spawned && snorkeler.Position.GetTerrain(map).IsWater) inWater = true;
        }));
        yield return swim;
        ctx.Begin("spearfishing.no-waves-snorkel").Subject(snorkeler)
            .Expect("snorkeling", true).Expect("inWater", true)
            .Observe("snorkeling", snorkeling).Observe("inWater", inWater).Observe("jobsSeen", string.Join(", ", jobsSeen))
            .Check(snorkeling && inWater, "a colonist did not go snorkeling and wade into the water without Waves");
        snorkeler.jobs.EndCurrentJob(JobCondition.InterruptForced);

        // Fins: the same pawn standing in the zone's shallow ocean, bare and then finned, in the same tick (so the light is the same).
        var rower = Kit.Worker(ctx, strips[0][0], WorkTypeDefOf.Cleaning);
        float bareMove = rower.GetStatValue(StatDefOf.MoveSpeed), bareSwim = rower.GetStatValue(SwimStatDefOf.Spearfishing_SwimSpeed);
        var fins = (Apparel)ThingMaker.MakeThing(Kit.Def("Spearfishing_WoodenFins"));
        rower.apparel.Wear(fins, dropReplacedApparel: false, locked: true);
        float finMove = rower.GetStatValue(StatDefOf.MoveSpeed), finSwim = rower.GetStatValue(SwimStatDefOf.Spearfishing_SwimSpeed);
        bool inShallow = rower.Position.GetTerrain(map) == TerrainDefOf.WaterOceanShallow;
        float ratio = bareMove > 0f ? finMove / bareMove : -1f, expected = bareSwim > 0f ? finSwim / bareSwim : -1f;
        ctx.Begin("spearfishing.no-waves-fins-speed").Subject(rower)
            .Setup($"Developer stood {rower.LabelShort} in shallow ocean at {rower.Position} and put {fins.LabelCap} on them")
            .Expect("swimSpeedRaised", true).Expect("moveSpeedRatio", expected.ToString("0.000"))
            .Observe("inShallowOcean", inShallow).Observe("swimSpeedBare", bareSwim.ToString("0.000")).Observe("swimSpeedFins", finSwim.ToString("0.000"))
            .Observe("swimSpeedRaised", finSwim > bareSwim).Observe("moveSpeedBare", bareMove.ToString("0.000")).Observe("moveSpeedFins", finMove.ToString("0.000"))
            .Observe("moveSpeedRatio", ratio.ToString("0.000"))
            .Check(inShallow && finSwim > bareSwim && finMove > bareMove && Kit.Near(ratio, expected, 0.01f),
                "fins did not raise move speed by their swim speed in the zone's shallow ocean without Waves");
        rower.apparel.Unlock(fins);
        rower.apparel.Remove(fins);
        fins.Destroy();

        // Wetsuit and buoy: no def names a Waves stat, both equip and read their own stats with no errors.
        var wetsuit = (Apparel)ThingMaker.MakeThing(DiveGearDefOf.Spearfishing_BasicWetsuit, GenStuff.DefaultStuffFor(DiveGearDefOf.Spearfishing_BasicWetsuit));
        var buoy = (Apparel)ThingMaker.MakeThing(Kit.Def("Spearfishing_WoodenBuoy"));
        float capacityBefore = rower.GetStatValue(SpearfishingDefOf.Spearfishing_StringerCapacity);
        string error = null;
        try
        {
            rower.apparel.Wear(wetsuit, dropReplacedApparel: false, locked: true);
            rower.apparel.Wear(buoy, dropReplacedApparel: false, locked: true);
        }
        catch (Exception e) { error = e.GetType().Name + ": " + e.Message; }
        float capacityAfter = rower.GetStatValue(SpearfishingDefOf.Spearfishing_StringerCapacity);
        var wavesStats = DefDatabase<StatDef>.AllDefsListForReading.Where(s => s.defName.StartsWith("Waves_")).Select(s => s.defName).ToList();
        var gearDefs = new[] { "Spearfishing_WoodenFins", "Spearfishing_PlasticFins", "Spearfishing_LongCarbonFins", "Spearfishing_BasicWetsuit",
                               "Spearfishing_NeopreneWetsuit", "Spearfishing_ThermalWetsuit", "Spearfishing_WoodenBuoy" };
        int wavesOffsets = gearDefs.Sum(d => Kit.Def(d).equippedStatOffsets?.Count(o => o.stat == null || o.stat.defName.StartsWith("Waves_")) ?? 0);
        ctx.Begin("spearfishing.no-waves-gear").Subject(rower)
            .Setup($"Developer put {wetsuit.LabelCap} and {buoy.LabelCap} on {rower.LabelShort}")
            .Expect("wavesStatDefs", "none").Expect("gearOffsetsOnWavesStats", 0).Expect("wetsuitAndBuoyWorn", true)
            .Expect("stringerCapacityWithBuoy", (capacityBefore + 4f).ToString("0.0")).Expect("exceptions", "none")
            .Observe("wavesStatDefs", wavesStats.Count == 0 ? "none" : string.Join(", ", wavesStats)).Observe("gearOffsetsOnWavesStats", wavesOffsets)
            .Observe("wetsuitAndBuoyWorn", rower.apparel.WornApparel.Contains(wetsuit) && rower.apparel.WornApparel.Contains(buoy))
            .Observe("stringerCapacityWithBuoy", capacityAfter.ToString("0.0")).Observe("exceptions", error ?? "none")
            .Check(wavesStats.Count == 0 && wavesOffsets == 0 && error == null && rower.apparel.WornApparel.Contains(wetsuit) &&
                   rower.apparel.WornApparel.Contains(buoy) && Kit.Near(capacityAfter, capacityBefore + 4f, 0.001f),
                "a gear def still names a Waves stat, or the wetsuit or buoy did not equip, or the buoy stopped adding stringer capacity");

        // Save-removal: a zone that holds deep cells (as a save made with Waves does) is saved and reloaded in the next segment.
        // The wading zones go first, so the reloaded giver has nothing but the deep zone to offer.
        foreach (var old in map.zoneManager.AllZones.OfType<Zone_Spearfishing>().ToList()) old.Delete();
        var zone = new Zone_Spearfishing(map.zoneManager);
        map.zoneManager.RegisterZone(zone);
        foreach (var c in deepOcean.Concat(deepLake)) zone.AddCell(c);
        ctx.Remember("deepZoneId", zone.ID.ToString(CultureInfo.InvariantCulture));
        ctx.Remember("deepZoneCells", zone.Cells.Count.ToString(CultureInfo.InvariantCulture));
        ctx.Remember("zonesBefore", map.zoneManager.AllZones.OfType<Zone_Spearfishing>().Count().ToString(CultureInfo.InvariantCulture));
        ctx.Remember("landX", (area.minX + 2).ToString(CultureInfo.InvariantCulture));
        ctx.Remember("landZ", (area.minZ + 2).ToString(CultureInfo.InvariantCulture));
        ctx.Setup($"Developer made a spearfishing zone of {zone.Cells.Count} deep ocean and deep lake cells directly, as a save made with Waves holds one, and saved the game");
        yield return Wait.Reload();
    }

    // After the reload: the deep zone keeps every cell, and it is unused.
    private static void ReloadedZone(BatchContext ctx)
    {
        var map = ctx.Map;
        var zones = map.zoneManager.AllZones.OfType<Zone_Spearfishing>().ToList();
        int wantedCells = int.Parse(ctx.Recall("deepZoneCells") ?? "-1", CultureInfo.InvariantCulture);
        var deep = zones.FirstOrDefault(z => z.Cells.Count == wantedCells && z.Cells.All(c => c.GetTerrain(map) == TerrainDefOf.WaterOceanDeep || c.GetTerrain(map) == TerrainDefOf.WaterDeep));
        int zonesBefore = int.Parse(ctx.Recall("zonesBefore") ?? "-1", CultureInfo.InvariantCulture);
        var landCell = new IntVec3(int.Parse(ctx.Recall("landX") ?? "0", CultureInfo.InvariantCulture), 0, int.Parse(ctx.Recall("landZ") ?? "0", CultureInfo.InvariantCulture));
        var diver = Diver(ctx, landCell);
        var cell = deep?.Cells.FirstOrDefault() ?? landCell;
        bool swimmable = WavesBridge.IsSwimmableFishingWater(map, cell);
        string error = null;
        bool offered = false;
        try { offered = Giver.NonScanJob(diver) != null; }
        catch (Exception e) { error = e.GetType().Name + ": " + e.Message; }
        ctx.Begin("spearfishing.no-waves-save-reload").Subject(diver)
            .Expect("zonesAfterLoad", zonesBefore).Expect("deepZoneCells", wantedCells).Expect("deepCellsUsable", false).Expect("giverOffersJob", false)
            .Expect("exceptions", "none")
            .Observe("zonesAfterLoad", zones.Count).Observe("deepZoneCells", deep?.Cells.Count ?? -1).Observe("deepCellsUsable", swimmable)
            .Observe("giverOffersJob", offered).Observe("exceptions", error ?? "none")
            .Check(zones.Count == zonesBefore && deep != null && !swimmable && !offered && error == null,
                "the deep-water zone lost cells on reload, counted as usable, or was offered as work without Waves");
    }
}

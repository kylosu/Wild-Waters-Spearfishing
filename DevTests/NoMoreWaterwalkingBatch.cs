using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using RimWorld;
using RimWorldDevTests;
using Verse;
using Verse.AI;

namespace Spearfishing.DevTests;

// Expected behaviour: spec .scratch/no-more-waterwalking, ticket 01, ADR 0029. With No More Waterwalking (satpyn.deepswimming)
// loaded and no Waves, deep ocean and deep lake are passable, so shallow-water mode fishes them: zones accept deep ocean and deep
// lake, a diver wades into a deep-ocean zone and brings catch home, and with the shark chance forced to 100% a deep-ocean dive
// meets a shark (the pole-spear diver is bitten). A shallow-ocean dive rolls no shark. The mod settings say deep water is waded
// into, not that it needs Waves, and the startup log holds no Spearfishing warnings.
//
// Run with `--mods no-more-waterwalking`; without that mod, or with Waves loaded, every case skips as blocked. Mechanical setup:
// one cleared area, four land columns on the west, then a deep-ocean block, a shallow-ocean block and a deep-lake block.
public class NoMoreWaterwalkingBatch : Batch
{
    private const string NoMoreWaterwalkingId = "satpyn.deepswimming", WavesId = "patrickschwarzer.waves";
    private const int Width = 36, Height = 24, Land = 4, TripTicks = 30000;

    public override string Id => "spearfishing-no-more-waterwalking";
    public override int MapSize => 125;
    public override int SegmentCount => 1;
    public override IReadOnlyList<PlannedCase> Plan { get; } = new[]
    {
        new PlannedCase("spearfishing.nmw-deep-zones", Levels.Mechanical),
        new PlannedCase("spearfishing.nmw-settings-line", Levels.Mechanical),
        new PlannedCase("spearfishing.nmw-deep-ocean-trip", Levels.PlayerWorkflow),
        new PlannedCase("spearfishing.nmw-shark-bites", Levels.PlayerWorkflow),
        new PlannedCase("spearfishing.nmw-no-shark-in-shallow-ocean", Levels.PlayerWorkflow),
        new PlannedCase("spearfishing.nmw-speargun-fires-in-deep-water", Levels.PlayerWorkflow),
        new PlannedCase("spearfishing.nmw-speargun-off-deep-water", Levels.Mechanical),
        new PlannedCase("spearfishing.nmw-speargun-in-chest-deep-river", Levels.Mechanical),
        new PlannedCase("spearfishing.nmw-clean-log", Levels.Mechanical),
    };

    private static bool OnDryLand(Pawn pawn) => pawn.Spawned && SpearfishingUtility.IsDryLand(pawn.Map, pawn.Position);

    private static int Catch(Map map) =>
        Kit.CountOnMap(map, SpearfishingDefOf.Spearfishing_RawFish) +
        map.mapPawns.AllPawnsSpawned.Sum(p => p.inventory?.innerContainer.Where(t => t.def == SpearfishingDefOf.Spearfishing_RawFish).Sum(t => t.stackCount) ?? 0);

    private static Zone_Spearfishing Zone(BatchContext ctx, IEnumerable<IntVec3> cells)
    {
        foreach (var z in ctx.Map.zoneManager.AllZones.OfType<Zone_Spearfishing>().ToList()) z.Delete();
        Find.Selector.ClearSelection();
        new Designator_ZoneAdd_Spearfishing().DesignateMultiCell(cells);
        return ctx.Map.zoneManager.AllZones.OfType<Zone_Spearfishing>().FirstOrDefault();
    }

    // Starting clothes and health conditions are cleared so the shark's bite is not softened and an old pawn is not downed by it.
    private static Pawn Diver(BatchContext ctx, IntVec3 cell)
    {
        var diver = Kit.Worker(ctx, cell, SpearfishingDefOf.Spearfishing, SkillDefOf.Melee);
        diver.equipment.DestroyAllEquipment();
        diver.inventory.DestroyAll();
        diver.apparel?.DestroyAll();
        diver.health.RemoveAllHediffs();
        var spear = (ThingWithComps)ThingMaker.MakeThing(SpearfishingDefOf.Spearfishing_PoleSpear);
        spear.TryGetComp<CompQuality>()?.SetQuality(QualityCategory.Normal, ArtGenerationContext.Colony);
        diver.equipment.AddEquipment(spear);
        ctx.Setup($"Developer equipped {diver.LabelShort} with a normal pole spear, emptied their inventory, took off their clothes and cleared their health conditions");
        return diver;
    }

    private static void Retire(BatchContext ctx, Pawn pawn)
    {
        pawn.workSettings?.SetPriority(SpearfishingDefOf.Spearfishing, 0);
        if (pawn.jobs?.curDriver is JobDriver_DiveTrip) pawn.jobs.EndCurrentJob(JobCondition.InterruptForced);
        if (pawn.Spawned) pawn.DeSpawn();
        Find.WorldPawns.PassToWorld(pawn);
        ctx.Setup($"Developer passed {pawn.LabelShort} to world pawns");
    }

    private static string[] ReadLog()
    {
        using var stream = new FileStream(UnityEngine.Application.consoleLogPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd().Split('\n');
    }

    public override IEnumerable<Wait> Segment(int index, BatchContext ctx)
    {
        if (!ModsConfig.IsActive(NoMoreWaterwalkingId) || ModsConfig.IsActive(WavesId))
        {
            Kit.SkipRemaining(ctx, this, "No More Waterwalking is not loaded, or Waves is (run with --mods no-more-waterwalking)", CoverageReasons.Blocked);
            yield break;
        }
        var map = ctx.Map;
        Kit.RemoveStartingColonists(ctx);
        var area = Kit.Area(ctx, Width, Height);
        int Col(IntVec3 c) => c.x - area.minX;
        int Row(IntVec3 c) => c.z - area.minZ;
        // Rows 0-9 deep ocean (cols 4-13) and deep lake (cols 16-25), rows 12-21 shallow ocean (cols 4-13). Rows 10-11 stay land.
        var deepOcean = area.Cells.Where(c => Col(c) is >= Land and < 14 && Row(c) < 10).ToList();
        var deepLake = area.Cells.Where(c => Col(c) is >= 16 and < 26 && Row(c) < 10 && !c.InNoZoneEdgeArea(map)).ToList();
        var shallow = area.Cells.Where(c => Col(c) is >= Land and < 14 && Row(c) is >= 12 and < 22).ToList();
        foreach (var c in deepOcean) map.terrainGrid.SetTerrain(c, TerrainDefOf.WaterOceanDeep);
        foreach (var c in deepLake) map.terrainGrid.SetTerrain(c, TerrainDefOf.WaterDeep);
        foreach (var c in shallow) map.terrainGrid.SetTerrain(c, TerrainDefOf.WaterOceanShallow);
        ctx.Setup($"Developer painted {deepOcean.Count} WaterOceanDeep, {deepLake.Count} WaterDeep and {shallow.Count} WaterOceanShallow cells in {area}; " +
                  $"WaterOceanDeep passability {TerrainDefOf.WaterOceanDeep.passability}, WaterDeep passability {TerrainDefOf.WaterDeep.passability}");
        yield return Wait.Frames(30);
        IntVec3 Start(int row) => area.Cells.First(c => Col(c) == 1 && Row(c) == row);

        // Zones: painted as a player would, no override, and nothing refused as too deep.
        var designator = new Designator_ZoneAdd_Spearfishing();
        int oceanOk = deepOcean.Count(c => designator.CanDesignateCell(c).Accepted), lakeOk = deepLake.Count(c => designator.CanDesignateCell(c).Accepted);
        string tooDeep = "Spearfishing_ZoneRefused_TooDeep".Translate().ToString();
        string FirstRefusal(List<IntVec3> cells) =>
            cells.Select(c => designator.CanDesignateCell(c)).Where(r => !r.Accepted).Select(r => r.Reason).FirstOrDefault() ?? "none";
        string oceanReason = FirstRefusal(deepOcean), lakeReason = FirstRefusal(deepLake);
        Find.Selector.ClearSelection();
        designator.DesignateMultiCell(deepOcean.Concat(deepLake).ToList());
        int zoned = map.zoneManager.AllZones.OfType<Zone_Spearfishing>().Sum(z => z.Cells.Count);
        ctx.Begin("spearfishing.nmw-deep-zones")
            .Expect("deepOceanAccepted", deepOcean.Count).Expect("deepLakeAccepted", deepLake.Count).Expect("refusalReason", "none")
            .Expect("zoneCells", deepOcean.Count + deepLake.Count)
            .Observe("deepOceanAccepted", oceanOk).Observe("deepLakeAccepted", lakeOk).Observe("oceanRefusal", oceanReason).Observe("lakeRefusal", lakeReason)
            .Observe("zoneCells", zoned)
            .Check(oceanOk == deepOcean.Count && lakeOk == deepLake.Count && oceanReason != tooDeep && lakeReason != tooDeep && zoned == deepOcean.Count + deepLake.Count,
                "deep ocean or deep lake was refused, or did not all join the zone, though No More Waterwalking makes them passable");

        // The mod settings page: the line says deep water is waded into, not that it needs Waves. Evidence is the still.
        var dialog = new Dialog_ModSettings(LoadedModManager.GetMod<SpearfishingMod>());
        Find.WindowStack.Add(dialog);
        yield return Wait.Frames(30);
        string shot = ReefBatch.Capture(MapScreenshot.RunDir(), "nmw-settings-line");
        for (int i = 0; i < 300 && !(File.Exists(shot) && new FileInfo(shot).Length > 0); i++) yield return Wait.Frames(1);
        dialog.Close(doCloseSound: false);
        yield return Wait.Frames(2);
        string key = SpearfishingSettings.ShallowWaterLineKey;
        string text = key.Translate().ToString();
        ctx.Begin("spearfishing.nmw-settings-line")
            .Setup($"Developer opened the Spearfishing mod settings; screenshot: {shot}") // not translated
            .Expect("key", "Spearfishing_SettingDeepWaterWading").Expect("lineTranslated", true).Expect("screenshotWritten", true)
            .Observe("key", key).Observe("line", text).Observe("lineTranslated", text != key)
            .Observe("screenshotWritten", File.Exists(shot) && new FileInfo(shot).Length > 0)
            .Check(key == "Spearfishing_SettingDeepWaterWading" && text != key && File.Exists(shot) && new FileInfo(shot).Length > 0,
                "the settings page still shows the shallow-water line, or the new line has no text, or the screenshot was not written");

        bool visualsBefore = SpearfishingMod.Settings.diveVisuals;
        Active();
        try
        {
            // A trip: with no shark forced (the harness holds the chance at 0), the diver wades into deep ocean and brings fish home.
            foreach (var w in Trip(ctx, Zone(ctx, deepOcean), Start(5))) yield return w;
            // Forced to 100%: the first deep dive meets a shark.
            SharkEncounter.ForcedChance = 1f;
            ctx.Setup("Developer forced the shark chance to 100%");
            foreach (var w in Bite(ctx, Zone(ctx, deepOcean), Start(5))) yield return w;
            foreach (var w in NoShark(ctx, Zone(ctx, shallow), shallow.Count, Start(16))) yield return w;
            foreach (var w in Speargun(ctx, area, deepOcean)) yield return w;
            SpeargunOffDeepWater(ctx, area);
            SpeargunInChestDeepRiver(ctx, area);
        }
        finally
        {
            SharkBatch.Active = false;
            SharkEncounter.ForcedChance = 0f;
            SpearfishingMod.Settings.diveVisuals = visualsBefore;
        }

        // Startup log: every Spearfishing warning starts with its tag, so none may be present.
        var lines = ReadLog().Where(l => l.Contains("[Spearfishing]")).Select(l => l.Trim()).ToList(); // not translated
        var logCase = ctx.Begin("spearfishing.nmw-clean-log").Expect("spearfishingLogLines", 0).Observe("spearfishingLogLines", lines.Count)
            .Observe("log", UnityEngine.Application.consoleLogPath);
        foreach (var line in lines) logCase.Evidence(line);
        logCase.Evidence("Errors logged during the run are counted in the run summary; the run must show 0.");
        logCase.Check(lines.Count == 0, "Spearfishing logged a warning or error with No More Waterwalking loaded");
    }

    // Set while this batch runs, so the harness leaves the forced chance alone.
    private static void Active() => SharkBatch.Active = true;

    private IEnumerable<Wait> Trip(BatchContext ctx, Zone_Spearfishing zone, IntVec3 start)
    {
        const string id = "spearfishing.nmw-deep-ocean-trip";
        var map = ctx.Map;
        var diver = Diver(ctx, start);
        if (!Kit.Require(ctx, id, (zone != null && zone.WorthADive, "the deep-ocean zone is worth a dive")))
        {
            Retire(ctx, diver);
            yield break;
        }
        diver.workSettings.SetPriority(SpearfishingDefOf.Spearfishing, 1);
        int catch0 = Catch(map), encounters0 = SharkEncounter.Encounters;
        bool tripSeen = false, wadedIn = false;
        void Watch()
        {
            if (diver.jobs.curDriver is JobDriver_DiveTrip) tripSeen = true;
            if (tripSeen && diver.Spawned && diver.Position.GetTerrain(map) == TerrainDefOf.WaterOceanDeep) wadedIn = true;
        }
        var trip = Wait.Until(() => tripSeen && diver.jobs.curDriver is not JobDriver_DiveTrip && OnDryLand(diver) && Catch(map) > catch0,
            TripTicks, Kit.All(Kit.KeepRested(diver), Watch));
        trip.While(() => diver.Dead || diver.Downed ? $"the diver was {(diver.Dead ? "killed" : "downed")}" : null);
        // A window at game pace (the film of a recorded run) over the wade out and the first dive, for the author to judge against
        // No More Waterwalking's sunk draw. The harness frames the whole test area, so the diver is small but in view.
        Find.Selector.ClearSelection();
        yield return Wait.Until(() => tripSeen, 600, Kit.KeepRested(diver));
        yield return GamePace.Watch(28, Kit.All(Kit.KeepRested(diver), Watch));
        yield return trip;
        diver.workSettings.SetPriority(SpearfishingDefOf.Spearfishing, 0);
        int fish = Catch(map) - catch0;
        ctx.Begin(id).Subject(diver)
            .Expect("tripTaken", true).Expect("wadedIntoDeepOcean", true).Expect("fishCaught", "> 0").Expect("sharks", 0)
            .Observe("tripTaken", tripSeen).Observe("wadedIntoDeepOcean", wadedIn).Observe("fishCaught", fish).Observe("tripEnded", !trip.TimedOut)
            .Observe("sharks", SharkEncounter.Encounters - encounters0)
            .Check(tripSeen && wadedIn && fish > 0 && !trip.TimedOut && SharkEncounter.Encounters == encounters0,
                "no diver waded into deep ocean and brought fish home");
        Retire(ctx, diver);
    }

    private IEnumerable<Wait> Bite(BatchContext ctx, Zone_Spearfishing zone, IntVec3 start)
    {
        const string id = "spearfishing.nmw-shark-bites";
        var map = ctx.Map;
        var diver = Diver(ctx, start);
        if (!Kit.Require(ctx, id, (zone != null && zone.WorthADive, "the deep-ocean zone is worth a dive")))
        {
            Retire(ctx, diver);
            yield break;
        }
        diver.workSettings.SetPriority(SpearfishingDefOf.Spearfishing, 1);
        int encounters0 = SharkEncounter.Encounters, bites0 = SharkEncounter.Bites, rolls0 = SharkEncounter.Rolls;
        var bite = DefDatabase<HediffDef>.GetNamedSilentFail("Bite");
        bool tripSeen = false, downed = false;
        void Watch()
        {
            if (diver.jobs.curDriver is JobDriver_DiveTrip) tripSeen = true;
            downed |= diver.Downed;
            // No second trip after the shark.
            if (SharkEncounter.Bites > bites0) diver.workSettings.SetPriority(SpearfishingDefOf.Spearfishing, 0);
        }
        var comes = Wait.Until(() => SharkEncounter.Encounters > encounters0, TripTicks, Kit.All(Kit.KeepRested(diver), Watch));
        yield return comes;
        if (comes.TimedOut)
        {
            ctx.Begin(id).Subject(diver).SetupFailed($"no shark came within {TripTicks} ticks (trip seen {tripSeen}, rolls {SharkEncounter.Rolls - rolls0})");
            Retire(ctx, diver);
            yield break;
        }
        var home = Wait.Until(() => diver.jobs.curDriver is not JobDriver_DiveTrip && OnDryLand(diver), 8000, Kit.All(Kit.KeepRested(diver), Watch));
        home.While(() => diver.Dead ? "the diver died" : null);
        yield return home;
        int injuries = diver.health.hediffSet.hediffs.Count(h => h.def == bite || (h is Hediff_MissingPart m && m.lastInjury == bite));
        ctx.Begin(id).Subject(diver)
            .Expect("encounters", 1).Expect("bites", 1).Expect("biteInjuries", 1).Expect("reachedShore", true).Expect("downed", false)
            .Observe("encounters", SharkEncounter.Encounters - encounters0).Observe("bites", SharkEncounter.Bites - bites0)
            .Observe("rolls", SharkEncounter.Rolls - rolls0).Observe("biteInjuries", injuries).Observe("reachedShore", !home.TimedOut)
            .Observe("downed", downed)
            .Check(SharkEncounter.Encounters - encounters0 == 1 && SharkEncounter.Bites - bites0 == 1 && injuries == 1 && !home.TimedOut && !downed,
                "the forced shark did not bite the deep-ocean diver once and let them reach the shore");
        Retire(ctx, diver);
    }

    // The order Harmony actually runs a method's patches in (its sorter applies before/after; GetPatchInfo lists them unsorted).
    private static string Owners(MethodBase method)
    {
        var info = Harmony.GetPatchInfo(method);
        if (info == null) return "none";
        var sorter = typeof(Harmony).Assembly.GetType("HarmonyLib.PatchFunctions")?.GetMethod("GetSortedPatchMethods", BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public);
        string Row(string kind, IEnumerable<Patch> patches)
        {
            var list = patches.ToArray();
            var sorted = sorter?.Invoke(null, new object[] { method, list, false }) as List<MethodInfo>;
            var names = sorted == null ? list.Select(p => $"{p.owner}({p.PatchMethod.Name}, unsorted)")
                : sorted.Select(m => $"{list.First(p => p.PatchMethod == m).owner}({m.Name})");
            return $"{kind}: " + string.Join(" > ", names);
        }
        return string.Join("; ", new[] { Row("prefixes", info.Prefixes), Row("postfixes", info.Postfixes) });
    }

    // With No More Waterwalking a colonist in deep water can't use ranged weapons, except the speargun (ADR 0029): a drafted
    // colonist standing on deep ocean with a speargun has the attack gizmo, can hit a wall on the shore and fires at it; the same
    // colonist with a vanilla rifle has no ranged gizmo and never fires. Their Harmony patch order is read out as evidence.
    private IEnumerable<Wait> Speargun(BatchContext ctx, CellRect area, List<IntVec3> deepOcean)
    {
        const string id = "spearfishing.nmw-speargun-fires-in-deep-water";
        var map = ctx.Map;
        // Pawns stand on deep ocean (area column 5) and shoot a steel wall on the land strip (column 2), three cells away.
        IntVec3 At(int col, int row) => area.Cells.First(c => c.x - area.minX == col && c.z - area.minZ == row);
        var gunCell = At(5, 2);
        var rifleCell = At(5, 6);
        var sources = new[] { (gunCell, "band speargun", Kit.Def("Spearfishing_BandSpeargun")), (rifleCell, "bolt-action rifle", Kit.Def("Gun_BoltActionRifle")) }; // not translated
        var rows = new List<(Pawn pawn, Thing wall, Verb verb, bool deep, bool gizmo, bool hits)>();
        var drafted = new List<Pawn>();
        Find.Selector.ClearSelection();
        foreach (var (cell, label, def) in sources)
        {
            var pawn = Kit.Worker(ctx, cell, SpearfishingDefOf.Spearfishing, SkillDefOf.Shooting);
            pawn.workSettings.SetPriority(SpearfishingDefOf.Spearfishing, 0);
            pawn.equipment.DestroyAllEquipment();
            var gun = (ThingWithComps)ThingMaker.MakeThing(def);
            gun.TryGetComp<CompQuality>()?.SetQuality(QualityCategory.Normal, ArtGenerationContext.Colony);
            pawn.equipment.AddEquipment(gun);
            var wall = GenSpawn.Spawn(ThingMaker.MakeThing(ThingDefOf.Wall, ThingDefOf.Steel), At(2, cell.z - area.minZ), map);
            pawn.drafter.Drafted = true;
            drafted.Add(pawn);
            ctx.Setup($"Developer equipped {pawn.LabelShort} with a {label} on {pawn.Position.GetTerrain(map).defName} at {pawn.Position}, built a steel wall at {wall.Position} and drafted them");
            var verb = gun.GetComp<CompEquippable>().PrimaryVerb;
            bool gizmo = gun.GetComp<CompEquippable>().verbTracker.GetVerbsCommands().Any(c => c is Command_VerbTarget t && t.verb == verb) &&
                         pawn.equipment.GetGizmos().Any(g => g is Command_VerbTarget);
            rows.Add((pawn, wall, verb, pawn.Position.GetTerrain(map) == TerrainDefOf.WaterOceanDeep, gizmo, verb.CanHitTarget(wall)));
        }
        string order = string.Join(" | ", new (string, MethodBase)[]
        {
            ("TryStartCastOn", AccessTools.Method(typeof(Verb), nameof(Verb.TryStartCastOn), new[] { typeof(LocalTargetInfo), typeof(LocalTargetInfo), typeof(bool), typeof(bool), typeof(bool), typeof(bool) })),
            ("CanHitTargetFrom", AccessTools.Method(typeof(Verb), nameof(Verb.CanHitTargetFrom))),
            ("GetVerbsCommands", AccessTools.Method(typeof(VerbTracker), nameof(VerbTracker.GetVerbsCommands))),
        }.Select(m => $"{m.Item1} {Owners(m.Item2)}"));
        var last = rows.Select(r => r.verb.LastShotTick).ToList();
        foreach (var r in rows) r.pawn.jobs.TryTakeOrderedJob(JobMaker.MakeJob(JobDefOf.AttackStatic, r.wall));
        var fire = Wait.Until(() => rows[0].verb.LastShotTick != last[0], 900, () => { });
        yield return fire;
        yield return Wait.Frames(300);
        bool gunShot = rows[0].verb.LastShotTick != last[0], rifleShot = rows[1].verb.LastShotTick != last[1];
        bool gunCast = rows[0].verb.TryStartCastOn(rows[0].wall), rifleCast = rows[1].verb.TryStartCastOn(rows[1].wall);
        ctx.Begin(id).Subject(rows[0].pawn)
            .Expect("bothOnDeepOcean", true).Expect("spearGizmo", true).Expect("spearCanHit", true).Expect("spearFired", true).Expect("spearTryStartCastOn", true)
            .Expect("rifleGizmo", false).Expect("rifleCanHit", false).Expect("rifleFired", false).Expect("rifleTryStartCastOn", false)
            .Observe("bothOnDeepOcean", rows.All(r => r.deep)).Observe("spearGizmo", rows[0].gizmo).Observe("spearCanHit", rows[0].hits).Observe("spearFired", gunShot)
            .Observe("spearTryStartCastOn", gunCast).Observe("rifleGizmo", rows[1].gizmo).Observe("rifleCanHit", rows[1].hits).Observe("rifleFired", rifleShot)
            .Observe("rifleTryStartCastOn", rifleCast).Observe("harmonyOrder", order)
            .Check(rows.All(r => r.deep) && rows[0].gizmo && rows[0].hits && gunShot && gunCast && !rows[1].gizmo && !rows[1].hits && !rifleShot && !rifleCast,
                "the speargun was not usable from deep water, or the rifle was");
        foreach (var r in rows)
        {
            r.pawn.jobs.EndCurrentJob(JobCondition.InterruptForced);
            r.pawn.drafter.Drafted = false;
            r.pawn.DeSpawn();
            Find.WorldPawns.PassToWorld(r.pawn);
            if (r.wall.Spawned) r.wall.Destroy();
        }
        ctx.Setup("Developer passed both shooters to world pawns and removed the walls");
    }

    // The speargun exemption reaches only as far as No More Waterwalking's block. A drafted colonist with a speargun on shallow ocean
    // and one on land each get exactly one attack gizmo (none added twice), can hit a wall in range, and can't hit a cell beyond the
    // speargun's range: a vanilla "no" off deep water stays a "no". Their block on CanHitTargetFrom tests the root cell, not where the
    // pawn stands, so a shot checked from a deep-ocean root is restored even for the colonist standing in shallow water.
    private static void SpeargunOffDeepWater(BatchContext ctx, CellRect area)
    {
        const string id = "spearfishing.nmw-speargun-off-deep-water";
        var map = ctx.Map;
        IntVec3 At(int col, int row) => area.Cells.First(c => c.x - area.minX == col && c.z - area.minZ == row);
        // Row 11 is the land strip between deep ocean (rows 0-9) and shallow ocean (rows 12-21).
        var wall = GenSpawn.Spawn(ThingMaker.MakeThing(ThingDefOf.Wall, ThingDefOf.Steel), At(6, 11), map);
        var deepRoot = At(6, 9);
        var far = At(6, 21);
        var sources = new[] { (At(6, 13), "shallow ocean"), (At(2, 11), "land") }; // not translated
        var rows = new List<(Pawn pawn, string where, bool offDeep, int commands, int gizmos, bool hits, bool farHit, bool fromDeepRoot)>();
        Find.Selector.ClearSelection();
        foreach (var (cell, where) in sources)
        {
            var pawn = Kit.Worker(ctx, cell, SpearfishingDefOf.Spearfishing, SkillDefOf.Shooting);
            pawn.workSettings.SetPriority(SpearfishingDefOf.Spearfishing, 0);
            pawn.equipment.DestroyAllEquipment();
            var gun = (ThingWithComps)ThingMaker.MakeThing(Kit.Def("Spearfishing_BandSpeargun"));
            gun.TryGetComp<CompQuality>()?.SetQuality(QualityCategory.Normal, ArtGenerationContext.Colony);
            pawn.equipment.AddEquipment(gun);
            pawn.drafter.Drafted = true;
            var terrain = pawn.Position.GetTerrain(map);
            ctx.Setup($"Developer equipped {pawn.LabelShort} with a band speargun on {terrain.defName} at {pawn.Position} ({where}) and drafted them; " +
                      $"steel wall at {wall.Position}, far cell {far}, deep-ocean root {deepRoot} ({deepRoot.GetTerrain(map).defName})"); // not translated
            var verb = gun.GetComp<CompEquippable>().PrimaryVerb;
            int commands = gun.GetComp<CompEquippable>().verbTracker.GetVerbsCommands().Count(c => c is Command_VerbTarget t && t.verb == verb);
            int gizmos = pawn.equipment.GetGizmos().Count(g => g is Command_VerbTarget);
            bool offDeep = !(terrain.IsWater && terrain.defName.EndsWith("Deep"));
            rows.Add((pawn, where, offDeep, commands, gizmos, verb.CanHitTarget(wall), verb.CanHitTarget(far),
                verb.CanHitTargetFrom(deepRoot, wall)));
        }
        var c0 = ctx.Begin(id).Subject(rows[0].pawn);
        foreach (var r in rows)
        {
            string p = r.where == "land" ? "land" : "shallow"; // not translated
            c0.Expect($"{p}OffDeepWater", true).Expect($"{p}Commands", 1).Expect($"{p}Gizmos", 1).Expect($"{p}CanHitWall", true)
                .Expect($"{p}CanHitBeyondRange", false).Expect($"{p}CanHitFromDeepRoot", true)
                .Observe($"{p}OffDeepWater", r.offDeep).Observe($"{p}Commands", r.commands).Observe($"{p}Gizmos", r.gizmos)
                .Observe($"{p}CanHitWall", r.hits).Observe($"{p}CanHitBeyondRange", r.farHit).Observe($"{p}CanHitFromDeepRoot", r.fromDeepRoot);
        }
        c0.Check(rows.All(r => r.offDeep && r.commands == 1 && r.gizmos == 1 && r.hits && !r.farHit && r.fromDeepRoot),
            "off deep water the speargun's gizmo was missing or doubled, a vanilla out-of-range miss was overturned, or a deep-ocean root was not restored");
        foreach (var r in rows)
        {
            r.pawn.drafter.Drafted = false;
            r.pawn.DeSpawn();
            Find.WorldPawns.PassToWorld(r.pawn);
        }
        if (wall.Spawned) wall.Destroy();
        ctx.Setup("Developer passed both shooters to world pawns and removed the wall");
    }

    // No More Waterwalking's deep test is by def name (`...Deep`), so chest-deep river blocks ranged verbs as deep ocean does. A drafted
    // colonist with a speargun standing in chest-deep river has one attack gizmo, can hit a wall on the bank and starts a cast at it;
    // one with a vanilla rifle in the same river has no gizmo, can't hit and can't start a cast.
    private static void SpeargunInChestDeepRiver(BatchContext ctx, CellRect area)
    {
        const string id = "spearfishing.nmw-speargun-in-chest-deep-river";
        var map = ctx.Map;
        IntVec3 At(int col, int row) => area.Cells.First(c => c.x - area.minX == col && c.z - area.minZ == row);
        // Columns 26-35 are untouched land: a chest-deep river patch at columns 29-32, rows 13-19, with the walls on the bank at column 27.
        var river = area.Cells.Where(c => c.x - area.minX is >= 29 and < 33 && c.z - area.minZ is >= 13 and < 20).ToList();
        foreach (var c in river) map.terrainGrid.SetTerrain(c, TerrainDefOf.WaterMovingChestDeep);
        ctx.Setup($"Developer painted {river.Count} WaterMovingChestDeep cells (passability {TerrainDefOf.WaterMovingChestDeep.passability})"); // not translated
        var sources = new[] { (At(30, 14), "band speargun", Kit.Def("Spearfishing_BandSpeargun")), (At(30, 18), "bolt-action rifle", Kit.Def("Gun_BoltActionRifle")) }; // not translated
        var rows = new List<(Pawn pawn, Thing wall, bool chestDeep, int gizmos, bool hits, bool cast)>();
        Find.Selector.ClearSelection();
        foreach (var (cell, label, def) in sources)
        {
            var pawn = Kit.Worker(ctx, cell, SpearfishingDefOf.Spearfishing, SkillDefOf.Shooting);
            pawn.workSettings.SetPriority(SpearfishingDefOf.Spearfishing, 0);
            pawn.equipment.DestroyAllEquipment();
            var gun = (ThingWithComps)ThingMaker.MakeThing(def);
            gun.TryGetComp<CompQuality>()?.SetQuality(QualityCategory.Normal, ArtGenerationContext.Colony);
            pawn.equipment.AddEquipment(gun);
            var wall = GenSpawn.Spawn(ThingMaker.MakeThing(ThingDefOf.Wall, ThingDefOf.Steel), At(27, cell.z - area.minZ), map);
            pawn.drafter.Drafted = true;
            ctx.Setup($"Developer equipped {pawn.LabelShort} with a {label} on {pawn.Position.GetTerrain(map).defName} at {pawn.Position}, built a steel wall at {wall.Position} and drafted them"); // not translated
            var verb = gun.GetComp<CompEquippable>().PrimaryVerb;
            int gizmos = pawn.equipment.GetGizmos().Count(g => g is Command_VerbTarget t && t.verb == verb);
            bool hits = verb.CanHitTarget(wall);
            bool cast = verb.TryStartCastOn(wall);
            rows.Add((pawn, wall, pawn.Position.GetTerrain(map) == TerrainDefOf.WaterMovingChestDeep, gizmos, hits, cast));
        }
        ctx.Begin(id).Subject(rows[0].pawn)
            .Expect("bothInChestDeepRiver", true).Expect("spearGizmos", 1).Expect("spearCanHit", true).Expect("spearTryStartCastOn", true)
            .Expect("rifleGizmos", 0).Expect("rifleCanHit", false).Expect("rifleTryStartCastOn", false)
            .Observe("bothInChestDeepRiver", rows.All(r => r.chestDeep)).Observe("spearGizmos", rows[0].gizmos).Observe("spearCanHit", rows[0].hits)
            .Observe("spearTryStartCastOn", rows[0].cast).Observe("rifleGizmos", rows[1].gizmos).Observe("rifleCanHit", rows[1].hits)
            .Observe("rifleTryStartCastOn", rows[1].cast)
            .Check(rows.All(r => r.chestDeep) && rows[0].gizmos == 1 && rows[0].hits && rows[0].cast && rows[1].gizmos == 0 && !rows[1].hits && !rows[1].cast,
                "the speargun was not usable from chest-deep river, or the rifle was");
        foreach (var r in rows)
        {
            r.pawn.jobs.EndCurrentJob(JobCondition.InterruptForced);
            r.pawn.stances.CancelBusyStanceHard();
            r.pawn.drafter.Drafted = false;
            r.pawn.DeSpawn();
            Find.WorldPawns.PassToWorld(r.pawn);
            if (r.wall.Spawned) r.wall.Destroy();
        }
        ctx.Setup("Developer passed both shooters to world pawns and removed the walls");
    }

    // A diver who makes a whole trip in shallow ocean makes no shark roll, with the chance forced to 100%.
    private IEnumerable<Wait> NoShark(BatchContext ctx, Zone_Spearfishing zone, int cells, IntVec3 start)
    {
        const string id = "spearfishing.nmw-no-shark-in-shallow-ocean";
        var map = ctx.Map;
        var diver = Diver(ctx, start);
        if (!Kit.Require(ctx, id, (zone != null && zone.Cells.Count == cells && zone.WorthADive, "the shallow-ocean zone covers every cell and is worth a dive")))
        {
            Retire(ctx, diver);
            yield break;
        }
        diver.workSettings.SetPriority(SpearfishingDefOf.Spearfishing, 1);
        int rolls0 = SharkEncounter.Rolls, encounters0 = SharkEncounter.Encounters, catch0 = Catch(map);
        bool tripSeen = false;
        var trip = Wait.Until(() => tripSeen && diver.jobs.curDriver is not JobDriver_DiveTrip && OnDryLand(diver) && Catch(map) > catch0,
            TripTicks, Kit.All(Kit.KeepRested(diver), () => tripSeen |= diver.jobs.curDriver is JobDriver_DiveTrip));
        trip.While(() => diver.Dead || diver.Downed ? "the diver was downed" : null);
        yield return trip;
        diver.workSettings.SetPriority(SpearfishingDefOf.Spearfishing, 0);
        ctx.Begin(id).Subject(diver)
            .Expect("rolls", 0).Expect("encounters", 0).Expect("fishCaught", "> 0").Expect("chance", "1")
            .Observe("rolls", SharkEncounter.Rolls - rolls0).Observe("encounters", SharkEncounter.Encounters - encounters0)
            .Observe("fishCaught", Catch(map) - catch0).Observe("chance", SharkEncounter.Chance).Observe("tripEnded", !trip.TimedOut)
            .Check(!trip.TimedOut && tripSeen && SharkEncounter.Rolls == rolls0 && SharkEncounter.Encounters == encounters0 && Catch(map) > catch0,
                "a shallow-ocean trip rolled a shark, or did not finish with catch");
        Retire(ctx, diver);
    }
}

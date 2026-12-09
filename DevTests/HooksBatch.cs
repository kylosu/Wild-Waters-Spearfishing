using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using RimWorld;
using RimWorldDevTests;
using Verse;
using Verse.AI;

namespace Spearfishing.DevTests;

// Zero cost while nobody dives: the six dive-only patches (three pawn draw patches, the swim pace floor and the two float-home
// guards, SeaTripHooks) are attached only while a sea trip or float home runs. Checked on a fresh colony, once a dive trip
// starts, after a save and load in the middle of that trip (the trip's toils are rebuilt on load, which attaches them again),
// and an hour after the trip ends.
public class HooksBatch : Batch, INeedsWaves
{
    private const string P = "spearfishing.hooks-";
    private const string None = P + "none-without-trip", Attached = P + "attached-on-trip", AfterLoad = P + "attached-after-load-mid-trip",
        Detached = P + "detached-after-trips-end";
    private const int Width = 20, Height = 10, Land = 6, StartLimit = 3000;
    // SeaTripHooks keeps the patches an hour after the last trip and checks every 250 ticks.
    private const int DetachTicks = GenDate.TicksPerHour + 500;

    public override string Id => "spearfishing-hooks";
    public override int SegmentCount => 2;
    public override IReadOnlyList<PlannedCase> Plan { get; } = new[]
    {
        new PlannedCase(None, Levels.Mechanical, "a fresh colony with nobody on a sea trip: none of the six dive-only patches is attached"),
        new PlannedCase(Attached, Levels.Mechanical, "once a diver sets out on a dive trip: all six are attached"),
        new PlannedCase(AfterLoad, Levels.Mechanical, "after a save and load in the middle of the trip: the diver is still on it and all six are attached"),
        new PlannedCase(Detached, Levels.Mechanical, "an hour after the trip ends, with nobody at sea: none is attached again"),
    };

    public override IEnumerable<Wait> Segment(int index, BatchContext ctx)
    {
        if (index == 1)
        {
            foreach (var wait in Reloaded(ctx)) yield return wait;
            yield break;
        }

        var n = ctx.Begin(None);
        Check(n, expectAttached: false);
        n.Conclude();

        var map = ctx.Map;
        Kit.RemoveStartingColonists(ctx);
        var area = Kit.Area(ctx, Width, Height);
        var land = area.Cells.Where(c => c.x - area.minX < Land).ToList();
        var sea = area.Cells.Where(c => c.x - area.minX >= Land).ToList();
        foreach (var c in sea) map.terrainGrid.SetTerrain(c, TerrainDefOf.WaterOceanDeep);
        Find.Selector.ClearSelection();
        new Designator_ZoneAdd_Spearfishing().DesignateMultiCell(sea);
        ctx.Setup($"Developer painted {sea.Count} cells of WaterOceanDeep in {area} beside {land.Count} land cells, with a spearfishing zone over the sea");

        var diver = Kit.Worker(ctx, land.First(c => c.x == area.minX + 2 && c.z == area.minZ + 2), SpearfishingDefOf.Spearfishing, SkillDefOf.Melee);
        diver.equipment.DestroyAllEquipment();
        diver.equipment.AddEquipment((ThingWithComps)ThingMaker.MakeThing(SpearfishingDefOf.Spearfishing_PoleSpear));
        ctx.Setup($"Developer gave {diver.LabelShort} a pole spear");

        var rested = Kit.KeepRested(diver);
        var started = Wait.Until(() => diver.jobs.curDriver is JobDriver_DiveTrip, StartLimit, rested);
        yield return started;
        // A few more ticks, so the diver is out in the water when the game is saved.
        yield return Wait.Ticks(120, rested);

        var a = ctx.Begin(Attached);
        a.Subject(diver);
        a.Step(diver.jobs.curDriver is JobDriver_DiveTrip, $"{diver.LabelShort} is on a dive trip (start window timed out {started.TimedOut})");
        Check(a, expectAttached: true);
        a.Conclude();

        ctx.Remember("diver", diver.ThingID);
        yield return Wait.Reload();
    }

    private IEnumerable<Wait> Reloaded(BatchContext ctx)
    {
        var map = ctx.Map;
        var diver = map.mapPawns.AllPawnsSpawned.FirstOrDefault(p => p.ThingID == ctx.Recall("diver"));

        var l = ctx.Begin(AfterLoad);
        l.Subject(diver);
        l.Step(diver?.jobs.curDriver is JobDriver_DiveTrip, "the diver is still on the dive trip after the load");
        Check(l, expectAttached: true);
        // Attached at run time, after the game's callers ran: the pace floor still takes effect, and still runs last.
        var costOriginal = AccessTools.Method(typeof(Pawn_PathFollower), "CostToMoveIntoCell", new[] { typeof(Pawn), typeof(IntVec3) });
        var pace = Harmony.GetPatchInfo(costOriginal)?.Postfixes.FirstOrDefault(p => p.owner == SpearfishingMod.HarmonyId);
        l.Observe("pacePriority", pace?.priority ?? -1).Step(pace?.priority == Priority.Last, "the swim pace postfix keeps its last priority");
        if (diver?.jobs.curDriver is JobDriver_SeaTrip trip)
        {
            var cell = GenAdj.CellsAdjacentCardinal(diver).FirstOrDefault(c => c.InBounds(map) && c.GetTerrain(map).IsWater);
            float floor = DiveRules.MoveTicksFloor(trip.Submerged, diagonal: false);
            float cost = cell.IsValid ? (float)costOriginal.Invoke(null, new object[] { diver, cell }) : -1f;
            l.Observe("stepCost", cost).Observe("paceFloor", floor)
                .Step(cell.IsValid && cost >= floor, $"a step into the sea costs at least the pace floor ({cost:0.#} ticks, floor {floor:0.#})");
        }
        l.Conclude();

        if (diver != null)
        {
            diver.workSettings.SetPriority(SpearfishingDefOf.Spearfishing, 0);
            diver.jobs.StopAll();
            ctx.Setup($"Developer turned {diver.LabelShort}'s Spearfishing work off and ended the trip");
        }
        yield return Wait.Ticks(DetachTicks, diver == null ? null : Kit.KeepRested(diver));

        var d = ctx.Begin(Detached);
        d.Step(diver != null && diver.jobs.curDriver is not JobDriver_SeaTrip && diver.jobs.curDriver is not JobDriver_FloatHome,
            "nobody is on a sea trip or floating home");
        Check(d, expectAttached: false);
        d.Conclude();
    }

    private static void Check(CaseScope c, bool expectAttached)
    {
        var targets = SeaTripHooks.Targets.ToList();
        var hooked = targets.Where(PatchedByUs).ToList();
        int want = expectAttached ? targets.Count : 0;
        c.Observe("hookedMethods", hooked.Count).Observe("hooksActive", SeaTripHooks.Active)
            .Evidence("attached on: " + (hooked.Count == 0 ? "none" : string.Join(", ", hooked.Select(m => m.DeclaringType?.Name + "." + m.Name))));
        c.Expect("hookedMethods", want).Step(targets.Count == 6 && hooked.Count == want,
            expectAttached ? "all six dive-only methods carry a Spearfishing patch" : "no dive-only method carries a Spearfishing patch");
        c.Expect("hooksActive", expectAttached).Step(SeaTripHooks.Active == expectAttached, expectAttached ? "SeaTripHooks reports active" : "SeaTripHooks reports inactive");
    }

    private static bool PatchedByUs(System.Reflection.MethodBase method)
    {
        var info = method == null ? null : Harmony.GetPatchInfo(method);
        return info != null && info.Prefixes.Concat(info.Postfixes).Any(p => p.owner == SpearfishingMod.HarmonyId &&
            SeaTripHooks.PatchMethods.Contains(p.PatchMethod));
    }
}

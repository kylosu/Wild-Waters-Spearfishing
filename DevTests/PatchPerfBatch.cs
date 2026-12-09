using System;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using RimWorld;
using RimWorldDevTests;
using UnityEngine;
using Verse;
using Verse.AI;

namespace Spearfishing.DevTests;

// The targeted perf cases (the shared perf recipe's second half): what Spearfishing adds to the hot paths it touches while a
// trip runs, timed with Stopwatch and no Dubs. Setup: one diver on a dive trip over a deep-ocean strip and 20 more colonists
// standing in the sea, so every read takes the in-water branch. The dive-only patches are on because the trip is (SeaTripHooks).
// Not in run-all: run it on the production DLL after a change to a hot path, as release-check asks.
public class PatchPerfBatch : Batch, INeedsWaves
{
    private const string PaceCase = "perf.swim-pace", DrawCase = "perf.pawn-draw-parms", StatCase = "perf.swim-speed-part";
    private const int Width = 30, Height = 12, Land = 6, Swimmers = 20, StartLimit = 3000;
    // Scales for a busy coast: 50 pawns walking take a step each about every 10 ticks, so 5 step costs and 5 Move Speed reads
    // (one per step) a tick; 50 pawns on screen drawn twice are 100 draws a frame. Budgets are a hundredth of a millisecond
    // a tick and a fiftieth a frame, leaving room for other mods on the same paths.
    private const int PaceScale = 5, DrawScale = 100, StatScale = 5;
    private const double PaceBudgetMs = 0.01, DrawBudgetMs = 0.02, StatBudgetMs = 0.01;

    public override string Id => "spearfishing-patch-perf";
    public override int SegmentCount => 1;
    public override IReadOnlyList<PlannedCase> Plan { get; } = new[]
    {
        new PlannedCase(PaceCase, Levels.Mechanical, $"the swim pace floor adds under {PaceBudgetMs} ms to {PaceScale} swimming step costs"),
        new PlannedCase(DrawCase, Levels.Mechanical, $"the face-down draw postfix adds under {DrawBudgetMs} ms to {DrawScale} pawn draws"),
        new PlannedCase(StatCase, Levels.Mechanical, $"the swim speed stat part adds under {StatBudgetMs} ms to {StatScale} Move Speed reads by swimmers (a tick of 50 pawns swimming)"),
    };

    public override IEnumerable<Wait> Segment(int index, BatchContext ctx)
    {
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
        var rested = Kit.KeepRested(diver);
        var started = Wait.Until(() => diver.jobs.curDriver is JobDriver_DiveTrip && WavesBridge.IsSwimmableFishingWater(map, diver.Position), StartLimit, rested);
        yield return started;
        ctx.Setup($"{diver.LabelShort} {(started.TimedOut ? "did not reach the water on a dive trip" : "is on a dive trip in the water")}; dive-only patches attached {SeaTripHooks.Active}");

        var pawns = new List<Pawn> { diver };
        var seaSpots = sea.Where(c => c.x - area.minX >= Land + 4 && c.GetFirstPawn(map) == null).Take(Swimmers).ToList();
        foreach (var c in seaSpots) pawns.Add(Kit.Worker(ctx, c, SpearfishingDefOf.Spearfishing));
        ctx.Setup($"Developer spawned {seaSpots.Count} more colonists standing in the sea; timing runs between ticks, so nobody moves");
        if (started.TimedOut || !SeaTripHooks.Active)
        {
            Kit.SkipRemaining(ctx, this, "no diver reached the water on a dive trip, so the dive-only patches are off", CoverageReasons.Blocked);
            yield break;
        }

        // ---- swim pace: the cost of stepping into each pawn's neighbouring sea cell ----------------------------------------
        var p = ctx.Begin(PaceCase);
        p.Subject(diver);
        var costOriginal = AccessTools.Method(typeof(Pawn_PathFollower), "CostToMoveIntoCell", new[] { typeof(Pawn), typeof(IntVec3) });
        var cost = AccessTools.MethodDelegate<Func<Pawn, IntVec3, float>>(costOriginal);
        var steps = pawns.Select(x => (pawn: x, cell: GenAdj.CellsAdjacent8Way(x).First(c => c.InBounds(map) && c.GetTerrain(map).IsWater))).ToList();
        int nextStep = 0;
        float sink = 0f;
        void Step() { var s = steps[nextStep++ % steps.Count]; sink += cost(s.pawn, s.cell); }
        var pace = PerfTiming.PatchCost(costOriginal, Step, calls: 2000);
        pace.Report(p, PaceScale, $"{PaceScale} step costs in a tick (50 pawns walking), while a trip runs");
        p.Expect("addedMsAtScale", $"< {PaceBudgetMs}").Step(pace.AddedMsPerCall * PaceScale < PaceBudgetMs, $"the pace floor adds under {PaceBudgetMs} ms to {PaceScale} steps");
        p.Conclude();

        // ---- pawn draw parameters: the face-down postfix on every drawn pawn ----------------------------------------------
        var d = ctx.Begin(DrawCase);
        var drawOriginal = AccessTools.Method(typeof(PawnRenderer), "GetDrawParms");
        var draw = AccessTools.MethodDelegate<Func<PawnRenderer, Vector3, float, Rot4, RotDrawMode, PawnRenderFlags, PawnDrawParms>>(drawOriginal);
        int nextDraw = 0;
        void Draw()
        {
            var x = pawns[nextDraw++ % pawns.Count];
            sink += draw(x.Drawer.renderer, x.DrawPos, 0f, x.Rotation, RotDrawMode.Fresh, PawnRenderFlags.None).facing.AsInt;
        }
        var drawCost = PerfTiming.PatchCost(drawOriginal, Draw, calls: 2000);
        drawCost.Report(d, DrawScale, $"{DrawScale} pawn draws in a frame (50 pawns on screen, drawn twice)");
        d.Expect("addedMsAtScale", $"< {DrawBudgetMs}").Step(drawCost.AddedMsPerCall * DrawScale < DrawBudgetMs, $"the postfix adds under {DrawBudgetMs} ms to {DrawScale} draws");
        d.Conclude();

        // ---- swim speed stat part: Move Speed read through the worker, so the stat cache can't hide the part ---------------
        var s = ctx.Begin(StatCase);
        var stat = StatDefOf.MoveSpeed;
        var parts = stat.parts.OfType<StatPart_SwimSpeed>().ToList();
        var removed = new List<(StatPart part, int index)>();
        try
        {
            s.Step(parts.Count == 1 && pawns.All(x => WavesBridge.IsSwimmableFishingWater(map, x.Position)), "Move Speed carries the part, and every pawn stands in swimmable water");
            int nextRead = 0;
            void Read() { var x = pawns[nextRead++ % pawns.Count]; sink += stat.Worker.GetValue(StatRequest.For(x)); }
            double with = PerfTiming.MsPerCall(Read, 2000);
            foreach (var part in parts) { removed.Add((part, stat.parts.IndexOf(part))); stat.parts.Remove(part); }
            double without = PerfTiming.MsPerCall(Read, 2000);
            double added = with - without;
            s.Observe("withPartMsPerRead", with).Observe("withoutPartMsPerRead", without).Observe("addedMsPerRead", added).Observe("addedMsAtScale", added * StatScale)
                .Evidence($"{pawns.Count} swimmers, median of 5 rounds of 2000 reads: {CaseScope.Format(with)} ms a read with the part, {CaseScope.Format(without)} ms without");
            s.Expect("addedMsAtScale", $"< {StatBudgetMs}").Step(added * StatScale < StatBudgetMs, $"the part adds under {StatBudgetMs} ms to {StatScale} reads");
        }
        finally
        {
            foreach (var (part, i) in removed) stat.parts.Insert(Math.Min(i, stat.parts.Count), part);
        }
        s.Conclude();
        ctx.Setup($"Timing sink {sink:0}"); // keeps the timed calls from being optimised away
    }
}

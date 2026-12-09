using System.Collections.Generic;
using System.Linq;
using RimWorld;
using RimWorldDevTests;
using Verse;
using Verse.AI;

namespace Spearfishing.DevTests;

// Expected behaviour: the right-click spearfishing order (the user, 2026-12-06; Source/Diving/FloatMenuOptionProvider_Spearfish.cs).
// - Right-clicking a spearfishing zone with one undrafted colonist selected offers "Prioritize spearfishing". Choosing it sends
//   the colonist on a player-forced trip into the clicked zone, starting at the clicked cell when they can reach it, even
//   when another zone is nearer.
// - Building the menu changes nothing the colonist wears. Choosing the order changes them into the dive gear and spear they
//   carry, as a trip from the work giver does.
// - When the colonist can't go the option is greyed out with the reason: no spear, too tired, not assigned to spearfishing.
// - Right-clicking water outside any spearfishing zone offers no spearfishing order.
//
// Mechanical setup: a strip of WaterOceanDeep beside land, with two spearfishing zones separated by an unzoned row. The menu
// is built through FloatMenuMakerMap.GetOptions, as a right-click builds it, and the order chosen by invoking the option's
// action. Each colonist is spawned and clicked for in the same tick, before the work giver can hand them a trip of its own.
// Fetching dive gear is turned off so a colonist without a spear has none brought to them; restored when the batch ends.
public class OrderBatch : Batch
{
    private const int Land = 4, Width = 14, Height = 16, Gap = 7;
    private const string Order = "spearfishing.order-sends-diver-to-clicked-zone", Gear = "spearfishing.order-changes-into-carried-gear",
        Refused = "spearfishing.order-greyed-out-with-reason", OutsideZone = "spearfishing.order-only-on-zones";

    public override string Id => "spearfishing-order";
    public override int SegmentCount => 1;
    public override IReadOnlyList<PlannedCase> Plan { get; } = new[]
    {
        new PlannedCase(Order, Levels.PlayerWorkflow),
        new PlannedCase(Gear, Levels.PlayerWorkflow),
        new PlannedCase(Refused, Levels.PlayerWorkflow),
        new PlannedCase(OutsideZone, Levels.Mechanical),
    };

    private static string Prioritize => "PrioritizeGenericSimple".Translate("spearfishing").CapitalizeFirst(); // not translated
    private static string Cannot => "CannotGenericWorkCustom".Translate("spearfish").CapitalizeFirst(); // not translated

    private static List<FloatMenuOption> Menu(Pawn pawn, IntVec3 cell) =>
        FloatMenuMakerMap.GetOptions(new List<Pawn> { pawn }, cell.ToVector3Shifted(), out _);

    // The spearfishing order among the options, offered or greyed out, or null.
    private static FloatMenuOption OrderOption(List<FloatMenuOption> options) =>
        options.FirstOrDefault(o => o.Label.StartsWith(Prioritize) || o.Label.StartsWith(Cannot + ":"));

    private static string Labels(List<FloatMenuOption> options) => string.Join(" | ", options.Select(o => o.Label));

    private static ThingWithComps Make(string def)
    {
        var d = Kit.Def(def);
        var thing = (ThingWithComps)ThingMaker.MakeThing(d, d.MadeFromStuff ? GenStuff.DefaultStuffFor(d) : null);
        thing.TryGetComp<CompQuality>()?.SetQuality(QualityCategory.Normal, ArtGenerationContext.Colony);
        return thing;
    }

    private static Pawn Diver(BatchContext ctx, IntVec3 at, bool spear)
    {
        var pawn = Kit.Worker(ctx, at, SpearfishingDefOf.Spearfishing, SkillDefOf.Melee);
        pawn.equipment.DestroyAllEquipment();
        pawn.inventory.DestroyAll();
        if (spear) pawn.equipment.AddEquipment(Make("Spearfishing_PoleSpear"));
        return pawn;
    }

    public override IEnumerable<Wait> Segment(int index, BatchContext ctx)
    {
        var map = ctx.Map;
        Kit.RemoveStartingColonists(ctx);
        var area = Kit.Area(ctx, Width, Height);
        var land = area.Cells.Where(c => c.x - area.minX < Land).ToList();
        var sea = area.Cells.Where(c => c.x - area.minX >= Land).ToList();
        foreach (var c in sea) map.terrainGrid.SetTerrain(c, TerrainDefOf.WaterOceanDeep);
        var nearCells = sea.Where(c => c.z - area.minZ < Gap).ToList();
        var farCells = sea.Where(c => c.z - area.minZ > Gap + 1).ToList();
        Find.Selector.ClearSelection();
        new Designator_ZoneAdd_Spearfishing().DesignateMultiCell(nearCells);
        Find.Selector.ClearSelection();
        new Designator_ZoneAdd_Spearfishing().DesignateMultiCell(farCells);
        Find.Selector.ClearSelection();
        var near = map.zoneManager.ZoneAt(nearCells[0]) as Zone_Spearfishing;
        var far = map.zoneManager.ZoneAt(farCells[0]) as Zone_Spearfishing;
        ctx.Setup($"Developer painted {sea.Count} cells of WaterOceanDeep in {area} beside {land.Count} land cells and zoned two spearfishing " +
                  $"zones, {nearCells.Count} cells to the south and {farCells.Count} to the north, with unzoned water between");

        bool fetchWas = SpearfishingMod.Settings.fetchDiveGear;
        try
        {
            SpearfishingMod.Settings.fetchDiveGear = false;
            ctx.Setup("Developer turned 'Spearfishers fetch dive gear' off");
            foreach (var wait in Ordered(ctx, area, near, far)) yield return wait;
            Refusals(ctx, area, far);
        }
        finally
        {
            SpearfishingMod.Settings.fetchDiveGear = fetchWas;
        }
    }

    private IEnumerable<Wait> Ordered(BatchContext ctx, CellRect area, Zone_Spearfishing near, Zone_Spearfishing far)
    {
        var map = ctx.Map;
        // Beside the near zone, so the work giver would pick that one.
        var diver = Diver(ctx, new IntVec3(area.minX + 2, 0, area.minZ + 2), spear: false);
        diver.apparel.DestroyAll();
        Apparel shirt = (Apparel)Make("Apparel_BasicShirt"), wetsuit = (Apparel)Make("Spearfishing_BasicWetsuit");
        diver.apparel.Wear(shirt, dropReplacedApparel: false);
        var spear = Make("Spearfishing_PoleSpear");
        diver.inventory.innerContainer.TryAdd(wetsuit);
        diver.inventory.innerContainer.TryAdd(spear);
        ctx.Setup($"Developer dressed {diver.LabelShort} in a shirt with nothing in hand, and put a basic wetsuit and a pole spear in their inventory");
        // The far zone's cell nearest its shore corner that is deep enough to dive at: a click nearer the shore now moves the
        // trip to deeper water (water-feel ticket 01).
        var corner = new IntVec3(area.minX + Land + 1, 0, area.maxZ - 2);
        IntVec3 clicked = far?.Cells.Where(c => SpearfishingUtility.DeepEnoughToDive(map, c, far)).OrderBy(c => c.DistanceToSquared(corner))
            .FirstOrFallback(corner) ?? corner;
        if (!Kit.Require(ctx, Order,
                (near != null && far != null && near != far, "the two zones are separate"),
                (near.WorthADive && far.WorthADive, "both zones are worth a dive"),
                (WavesBridge.WavesSwimming, "Waves swimming is on"),
                (map.zoneManager.ZoneAt(clicked) == far, "the clicked cell is in the far zone"),
                (diver.Position.DistanceToSquared(near.Cells[0]) < diver.Position.DistanceToSquared(far.Cells[0]), "the near zone is nearer the diver")))
        {
            Kit.SkipRemaining(ctx, this, "the setup failed", CoverageReasons.Blocked);
            yield break;
        }

        var options = Menu(diver, clicked);
        var option = OrderOption(options);
        bool unchangedByMenu = diver.apparel.WornApparel.Contains(shirt) && diver.inventory.innerContainer.Contains(wetsuit) && diver.equipment.Primary == null;
        option?.action?.Invoke();
        Job job = diver.CurJob;
        bool changedAtOrder = diver.apparel.WornApparel.Contains(wetsuit) && diver.equipment.Primary == spear;
        bool shirtStowed = diver.inventory.innerContainer.Contains(shirt);
        string worn = $"worn: {string.Join(", ", diver.apparel.WornApparel.Select(a => a.def.defName))}; in hand: {diver.equipment.Primary?.def.defName ?? "nothing"}";

        // The trip keeps going: the diver walks out into the water on it.
        var swimming = Wait.Until(() => diver.Position.GetTerrain(map).IsWater || diver.CurJobDef != SpearfishingDefOf.Spearfishing_Spearfish,
            2500, Kit.KeepRested(diver));
        yield return swimming;

        var c1 = ctx.Begin(Order).Subject(diver);
        c1.Note($"options at {clicked}: {Labels(options)}");
        c1.Note($"job after choosing: {job?.def.defName ?? "none"} at {job?.targetA.Cell}, forced {job?.playerForced}; " +
                $"afterwards {diver.CurJobDef?.defName} at {diver.Position}");
        c1.Step(option != null && option.action != null && option.Label.StartsWith(Prioritize), $"the menu offers '{Prioritize}'");
        c1.Step(job?.def == SpearfishingDefOf.Spearfishing_Spearfish && job.playerForced, "choosing it gives the diver a player-forced spearfishing trip");
        c1.Step(job != null && job.targetA.Cell == clicked, "the trip starts at the clicked cell");
        c1.Step(job != null && map.zoneManager.ZoneAt(job.targetA.Cell) == far, "the trip is in the clicked zone, not the nearer one");
        c1.Step(!swimming.TimedOut && diver.CurJobDef == SpearfishingDefOf.Spearfishing_Spearfish, "the diver stays on the trip into the water");
        c1.Conclude();

        var c2 = ctx.Begin(Gear).Subject(diver);
        c2.Note($"at the order, {worn}");
        c2.Step(unchangedByMenu, "building the menu left the diver in the shirt with the gear and spear in the inventory");
        c2.Step(changedAtOrder, "choosing the order put on the carried wetsuit and the carried spear");
        c2.Step(shirtStowed, "the shirt the wetsuit displaced is in the inventory");
        c2.Conclude();
    }

    private void Refusals(BatchContext ctx, CellRect area, Zone_Spearfishing far)
    {
        var map = ctx.Map;
        IntVec3 clicked = new IntVec3(area.minX + Land + 1, 0, area.maxZ - 2);
        var noSpear = Diver(ctx, new IntVec3(area.minX + 1, 0, area.maxZ - 1), spear: false);
        var tired = Diver(ctx, new IntVec3(area.minX + 1, 0, area.maxZ - 3), spear: true);
        tired.needs.rest.CurLevelPercentage = 0.05f;
        var unassigned = Diver(ctx, new IntVec3(area.minX + 1, 0, area.maxZ - 5), spear: true);
        unassigned.workSettings.SetPriority(SpearfishingDefOf.Spearfishing, 0);
        ctx.Setup($"Developer spawned {noSpear.LabelShort} with no spear, {tired.LabelShort} with a spear at 5% Rest, and {unassigned.LabelShort} " +
                  "with a spear but Spearfishing set to 0");

        var c3 = ctx.Begin(Refused);
        foreach (var (pawn, reason, what) in new[]
                 {
                     (noSpear, (string)"Spearfishing_OrderNoSpear".Translate(), "no spear"),
                     (tired, (string)"Spearfishing_OrderTooTired".Translate(), "too tired"),
                     (unassigned, (string)"CannotPrioritizeNotAssignedToWorkType".Translate(SpearfishingDefOf.Spearfishing.gerundLabel), "not assigned"),
                 })
        {
            var options = Menu(pawn, clicked);
            var option = OrderOption(options);
            c3.Note($"{pawn.LabelShort}: {Labels(options)}");
            c3.Step(option != null && option.action == null && option.Label.Contains(reason.CapitalizeFirst()),
                $"{what}: the order is greyed out, giving '{reason}'");
        }
        c3.Conclude();

        var spare = Diver(ctx, new IntVec3(area.minX + 1, 0, area.maxZ - 7), spear: true);
        IntVec3 between = new IntVec3(area.minX + Land + 1, 0, area.minZ + Gap);
        IntVec3 ashore = new IntVec3(area.minX + 2, 0, area.minZ + Gap);
        var c4 = ctx.Begin(OutsideZone).Subject(spare);
        var water = Menu(spare, between);
        var land = Menu(spare, ashore);
        var inZone = Menu(spare, clicked);
        c4.Note($"unzoned water {between}: {Labels(water)}; land {ashore}: {Labels(land)}; zone {clicked}: {Labels(inZone)}");
        c4.Step(map.zoneManager.ZoneAt(between) == null && OrderOption(water) == null, "unzoned water offers no spearfishing order");
        c4.Step(OrderOption(land) == null, "land offers no spearfishing order");
        c4.Step(OrderOption(inZone)?.action != null, "the same colonist is offered the order on the zone");
        c4.Conclude();
    }
}

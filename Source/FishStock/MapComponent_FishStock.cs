using System.Collections.Generic;
using RimWorld;
using Verse;

namespace Spearfishing;

// Owns one map's sea floor and fish stock: the reef grid (reef and kelp), the fish stock of each body of fishing water
// (ADR 0013) and its hourly regrowth. RimWorld adds a MapComponent to every map, including maps from saves made before the
// mod. Without the mod a save keeps only this component's missing class, which the map drops, so the sea and the terrain
// are untouched (ADR 0008).
public partial class MapComponent_FishStock : MapComponent
{
    private FishStockModel stock;
    private List<SavedBody> loadedBodies;

    // The fishing water list the saved body fractions were recorded against: 0 for saves from before shallow freshwater was
    // fishing water (waves-optional ticket 01), 1 since. Saved beside the fractions, so only while some water is fished.
    private const int FishWaterVersion = 1;
    private int loadedFishWaterVersion = FishWaterVersion;

    // Whether the loaded fractions belong to the old water list and still wait to be reconciled.
    private bool LoadedFromOldWater => loadedBodies != null && loadedFishWaterVersion < FishWaterVersion;

    // The reef grid (reef and kelp over plain ocean terrain), its counts and the grown floor (ADR 0025), saved as "reef" and
    // "grownCells". Made on first use rather than in the constructor so it never reads map.cellIndices before the map has them,
    // and never replaced, because the nursery holds a delegate to it.
    private SeaFloor seaFloor;

    private SeaFloor Floor => seaFloor ??= new SeaFloor(map.cellIndices.NumGridCells, urchins, i => IsOcean(map.terrainGrid.TerrainAt(i)));

    public MapComponent_FishStock(Map map) : base(map)
    {
        Outbreaks = new Outbreaks(map);
    }

    // Threat events (threat events ticket 01): the outbreaks active on this map, saved with the fish stock.
    public Outbreaks Outbreaks { get; }

    public FishStockModel Stock => stock ??= new FishStockModel(map.Size.x, map.Size.z, IsFishingWater, loadedBodies, ReefWeightAt,
        LoadedFromOldWater ? WasFishingWater : null);

    public static FishStockModel For(Map map) => map.GetComponent<MapComponent_FishStock>().Stock;

    public static MapComponent_FishStock Of(Map map) => map.GetComponent<MapComponent_FishStock>();

    // The body of fishing water at a cell, or -1.
    public int BodyAt(IntVec3 cell) => cell.InBounds(map) ? Stock.BodyAt(map.cellIndices.CellToIndex(cell)) : -1;

    // The stock fraction of the body of water at a cell: the catch chance's stock term and what the shoals read. 0 off
    // fishing water.
    public float StockFractionAt(IntVec3 cell) => Stock.StockFraction(BodyAt(cell));

    // Takes a catch from the body of water at a cell; returns the fish taken.
    public float TakeCatchAt(IntVec3 cell, float fish = 1f) => Stock.TakeCatch(BodyAt(cell), fish);

    // Ticket 22: how deep each fishing water cell reads, 0 to 1, below zero off fishing water. Built on first use and after a
    // terrain change, never saved. Ticket 23's fish read it too.
    private SwimDepthGrid swimDepth;

    public static float SwimDepthAt(Map map, IntVec3 cell) => Of(map)?.SwimDepth.DepthAt(cell) ?? -1f;

    // Steps from the shore (SwimDepthGrid.ShoreStepsAt): 0 off fishing water.
    public static int ShoreStepsAt(Map map, IntVec3 cell) => Of(map)?.SwimDepth.ShoreStepsAt(cell) ?? 0;

    // Water-feel ticket 01: fishing water far enough from land for shoal fish (any river water will do).
    public static bool OpenWaterForFish(Map map, IntVec3 cell) =>
        WavesBridge.IsSwimmableFishingWater(map, cell) &&
        ShoreStepsAt(map, cell) >= DiveRules.FishShoreStepsFor(SpearfishingUtility.IsRiver(cell.GetTerrain(map)));

    private SwimDepthGrid SwimDepth => swimDepth ??= new SwimDepthGrid(map);

    // A terrain change can reshape the bodies of fishing water, so they are found again on the next question.
    internal void Notify_TerrainChanged()
    {
        swimDepth?.Notify_TerrainChanged();
        stock?.Notify_WaterChanged();
    }

    public int ReefCellCount => Floor.ReefCount;

    public int KelpCellCount => Floor.KelpCount;

    public int SeagrassCellCount => Floor.SeagrassCount;

    // The mark on one cell where it shows: landfill, a bridge or a floor over it hides reef and kelp, and taking that away
    // brings them back.
    public FloorMark MarkAt(int index) => Floor.MarkAt(index);

    public FloorMark MarkAt(IntVec3 cell) => MarkAt(map.cellIndices.CellToIndex(cell));

    // The mark the reef grid holds for a cell, whatever covers it and whether or not urchins grazed it, leaving out floor divers
    // restored: the reef beyond the map edge continues these (horizon-edge ticket 02). An artificial reef's cell can't be told
    // from generated reef, so it counts.
    public FloorMark GeneratedMarkAt(IntVec3 cell)
    {
        int index = map.cellIndices.CellToIndex(cell);
        return Floor.IsGrown(index) ? FloorMark.Bare : Floor.StoredMarkAt(index);
    }

    public bool IsReef(int index) => MarkAt(index) == FloorMark.Reef;

    public bool IsReef(IntVec3 cell) => IsReef(map.cellIndices.CellToIndex(cell));

    public bool IsKelp(IntVec3 cell) => MarkAt(cell).IsKelp();

    // Reef, kelp or seagrass that shows: the floors urchins graze. An urchin barren's cells, barren or recovering, keep their
    // mark but count as none of them (threat events ticket 02).
    public bool IsHabitat(IntVec3 cell) => IsHabitat(map.cellIndices.CellToIndex(cell));

    private bool IsHabitat(int index) => LiveMarkAt(index).IsHabitat();

    // What a cell counts toward its water's reef share, which speeds regrowth (ADR 0016, ADR 0030): 1 for reef and kelp, a half
    // for seagrass, 0 for bare floor and for grazed or covered cells.
    public float ReefWeightAt(int index) => Floor.ReefWeight(index);

    public float ReefWeightAt(IntVec3 cell) => ReefWeightAt(map.cellIndices.CellToIndex(cell));

    // The catch chance's floor factor at a cell, and how divers rank dive spots: highest over reef and kelp, then seagrass, 1 over
    // bare floor.
    public float FloorFactorAt(int index) => Floor.FloorFactor(index);

    public float FloorFactorAt(IntVec3 cell) => FloorFactorAt(map.cellIndices.CellToIndex(cell));

    // Marks or clears reef on one cell; clearing leaves kelp alone.
    public void SetReef(IntVec3 cell, bool value)
    {
        FloorMark now = Floor.StoredMarkAt(map.cellIndices.CellToIndex(cell));
        if (value) SetMark(cell, FloorMark.Reef);
        else if (now == FloorMark.Reef) SetMark(cell, FloorMark.Bare);
    }

    // Writes one cell's mark, whatever its terrain is now. Map generation, developer tools and a later artificial reef write
    // here; nothing writes reef or kelp terrain. The overlays refresh. The fish stock and capacity don't change (ADR 0013),
    // but the body's reef count does, which speeds its regrowth (ADR 0016); only a mark that shows counts.
    public void SetMark(IntVec3 cell, FloorMark mark)
    {
        int index = map.cellIndices.CellToIndex(cell);
        PassOn(cell, index, mark, Floor.Write(index, mark));
    }

    // Passes one floor write on to everything that draws or counts the floor, in the order SetMark always used.
    private void PassOn(IntVec3 cell, int index, FloorMark mark, FloorChange change)
    {
        if (!change.Changed) return;
        // Cleared floor is no longer restored floor, and a nursery cell shades as waiting again.
        if (change.LeftGrown) nursery?.Notify_ShadeChanged(index);
        stock?.Notify_FloorChanged(index, change.WasWeight, change.IsWeight);
        // Cleared floor is no longer grazed either: only reef and kelp can be barren (threat events ticket 02).
        if (mark == FloorMark.Bare) urchins.Remove(index);
        // The edge fade reaches one cell past the patch, which can sit in the next section.
        map.mapDrawer.MapMeshDirty(cell, (ulong)MapMeshFlagDefOf.Terrain, regenAdjacentCells: true, regenAdjacentSections: false);
    }

    public bool IsGrown(IntVec3 cell) => Floor.IsGrown(map.cellIndices.CellToIndex(cell));

    public int GrownCellCount => Floor.GrownCount;

    // Grows one cell (ADR 0025): it takes `kind` and joins the grown floor the nursery places frames beside. It stays in the
    // reef nursery.
    public void Grow(IntVec3 cell, FloorMark kind)
    {
        if (kind == FloorMark.Bare) return;
        int index = map.cellIndices.CellToIndex(cell);
        PassOn(cell, index, kind, Floor.Grow(index, kind));
        // A grown nursery cell shades fainter (ticket 09).
        nursery?.Notify_ShadeChanged(index);
    }

    // A map that finishes loading or generating first turns old restoration designations into nursery cells, then takes the
    // current fish stock management setting (ManagementGate), so a switch made at the main menu reaches it.
    public override void FinalizeInit()
    {
        ConvertOldRestorationMarks();
        ManagementGate.Apply(map);
    }

    // Regrowth is hourly; on other ticks this is one integer compare. The rule follows the fish stock management setting:
    // logistic when on, flat when off. With management on and Odyssey sharing the fish, Odyssey's population then keeps pace
    // with what each body gained (ticket 08, ADR 0015), so the logistic regrowth reaches the dives that read the lower fraction.
    public override void MapComponentTick()
    {
        SeaTripHooks.Tick();
        // Changed divers change back ashore (DiveKit); with none, one count compare.
        if (diveKits.Count > 0 && Find.TickManager.TicksGame % DiveKit.CheckInterval == 0) DiveKit.Tick(diveKits);
        if (Find.TickManager.TicksGame % GenDate.TicksPerHour != 0) return;
        PruneStalePlans();
        PlaceNurseryFrames();
        if (FishStockManagement.On) AdvanceUrchins(1);
        if (stock == null && loadedBodies == null) return;
        // Invasive predators grow whether or not the water is fished (threat events ticket 03).
        stock?.GrowPredatorsOneHour();
        bool keepPace = FishStockManagement.On && OdysseyFish.Sharing && Stock.AnyBelowCapacity;
        if (keepPace) SnapshotFractions();
        Stock.RegrowOneHour(FishStockManagement.Rule);
        if (keepPace) OdysseyFish.KeepPace(map, fractionsBefore);
    }

    // Each body's stock fraction before the hour's regrowth, by body; reused hour to hour.
    private float[] fractionsBefore;

    private void SnapshotFractions()
    {
        int count = Stock.BodyCount;
        if (fractionsBefore == null || fractionsBefore.Length != count) fractionsBefore = new float[count];
        for (int b = 0; b < count; b++) fractionsBefore[b] = Stock.StockFraction(b);
    }

    // The reef grid is saved like vanilla's per-cell grids: LookByteArray deflates it, and a reefless sea saves nothing.
    // The fish stock saves one cell and the stock fraction of each body below capacity; on load the bodies are found again
    // from the terrain and each takes the fraction saved for the body holding its cell, or starts full. The per-cell
    // depletion grid of saves before ADR 0013 ("fishDepletion") is never read, so those maps start every body full.
    public override void ExposeData()
    {
        bool saving = Scribe.mode == LoadSaveMode.Saving;
        List<int> bodyCells = null;
        List<float> bodyFractions = null;
        if (saving)
        {
            // Fractions loaded from the old water list are reconciled first, so the save names today's bodies.
            List<SavedBody> bodies = stock != null || LoadedFromOldWater ? Stock.SaveState() : loadedBodies;
            if (bodies != null && bodies.Count > 0)
            {
                bodyCells = bodies.ConvertAll(b => b.Cell);
                bodyFractions = bodies.ConvertAll(b => b.Fraction);
            }
        }
        // Written only while some water is fished, so a full sea saves nothing at all.
        if (!saving || bodyCells != null)
        {
            Scribe_Collections.Look(ref bodyCells, "fishBodyCells", LookMode.Value);
            Scribe_Collections.Look(ref bodyFractions, "fishBodyFractions", LookMode.Value);
            ExposeFishWaterVersion();
        }
        // Kelp shares the reef grid (ticket 38), so saves gain no field and old saves load unchanged.
        byte[] reefSaved = saving ? Floor.Bytes() : null;
        DataExposeUtility.LookByteArray(ref reefSaved, "reef");
        // Grown floor (ADR 0025), written only while there is some.
        List<int> grownCells = saving && Floor.GrownCount > 0 ? new List<int>(Floor.GrownCells) : null;
        if (!saving || grownCells != null) Scribe_Collections.Look(ref grownCells, "grownCells", LookMode.Value);
        if (Scribe.mode == LoadSaveMode.LoadingVars) Floor.LoadGrown(grownCells);
        // The reef nursery (ticket 08), written only while it has cells.
        Nursery.ExposeData();
        // What each artificial reef frame will grow into (ticket 10), written only while some has a plan.
        ExposeFramePlans(saving);
        ExposeNurseryBlueprints(saving);
        // An urchin barren and its recovering cells (threat events ticket 02), written only while there are some.
        ExposeUrchins();
        // Active threat outbreaks, written only while there is one.
        Outbreaks.ExposeData();
        ExposePredators(saving);
        ExposeDiveKits(saving);
        // Spearfishing zones are saved here, not in the zone manager, so a save without the mod keeps its other zones (ADR 0009).
        List<Zone_Spearfishing> zones = saving ? ZoneSaveSplit.ToSave(map) : null;
        Scribe_Collections.Look(ref zones, "spearfishingZones", LookMode.Deep);
        if (Scribe.mode == LoadSaveMode.LoadingVars)
        {
            ZoneSaveSplit.Restore(map, zones);
            loadedBodies = null;
            if (bodyCells != null && bodyFractions != null)
            {
                loadedBodies = new List<SavedBody>();
                for (int i = 0; i < bodyCells.Count && i < bodyFractions.Count; i++) loadedBodies.Add(new SavedBody(bodyCells[i], bodyFractions[i]));
            }
            stock = null;
            Floor.LoadBytes(reefSaved);
        }
    }

    // Invasive predators (threat events ticket 03): the anchor cell, count and maximum, written only while there are some. The
    // model is made at PostLoadInit to take them, after the stock fractions have loaded.
    private void ExposePredators(bool saving)
    {
        bool any = saving && stock != null && stock.HasPredators;
        if (saving && !any) return;
        int cell = any ? stock.PredatorCell : -1;
        float count = any ? stock.PredatorCount : 0f, maximum = any ? stock.PredatorMaximum : 0f;
        Scribe_Values.Look(ref cell, "predatorCell", -1);
        Scribe_Values.Look(ref count, "predatorCount");
        Scribe_Values.Look(ref maximum, "predatorMax");
        if (Scribe.mode == LoadSaveMode.LoadingVars && count > 0f) loadedPredators = (cell, count, maximum);
        if (Scribe.mode != LoadSaveMode.PostLoadInit || loadedPredators == null) return;
        (int c, float n, float max) = loadedPredators.Value;
        loadedPredators = null;
        Stock.SetPredators(c, n, max);
    }

    private (int cell, float count, float maximum)? loadedPredators;

    // Absent in saves from before the marker, which read as version 0.
    private void ExposeFishWaterVersion()
    {
        int version = FishWaterVersion;
        Scribe_Values.Look(ref version, "fishWaterVersion", 0, forceSave: true);
        if (Scribe.mode == LoadSaveMode.LoadingVars) loadedFishWaterVersion = version;
    }

    private static bool IsOcean(TerrainDef terrain) => terrain == TerrainDefOf.WaterOceanShallow || terrain == TerrainDefOf.WaterOceanDeep;

    // Bodies of fishing water follow the terrain alone (ADR 0010's terrain list), not Waves' swim cells, so they don't move
    // with Waves' settings. Frozen water reads as ice, so it is no fishing water while frozen.
    private bool IsFishingWater(int index) => WavesBridge.IsFishingWater(map.terrainGrid.TerrainAt(index));

    private bool WasFishingWater(int index) => WavesBridge.WasFishingWaterBeforeShallowFreshwater(map.terrainGrid.TerrainAt(index));
}

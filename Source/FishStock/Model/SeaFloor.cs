using System;
using System.Collections.Generic;

namespace Spearfishing;

// What one write to the sea floor changed, for the owner to pass on to the fish stock, the nursery shade and the floor mesh.
// WasWeight is read before the write and IsWeight after it, both counting terrain and urchins as ReefWeight does.
public struct FloorChange
{
    public bool Changed;
    public float WasWeight;
    public float IsWeight;

    // The write cleared a grown cell, so it left the grown floor.
    public bool LeftGrown;
}

// One map's sea floor (ADR 0008, ADR 0025): the reef grid (one FloorMark byte per cell), its reef and kelp counts, and the grown
// floor. The owner (MapComponent_FishStock) saves it and passes each change on; this class keeps the bookkeeping that used to
// hold by call order: a write reads what showed before it, counts move with the byte, and clearing a grown cell drops it from
// the grown floor. Plain C#, cells are grid indices; tested under dotnet test.
public sealed class SeaFloor
{
    private readonly int cellCount;
    private readonly UrchinBarren urchins;

    // Whether a cell's terrain lets its mark show: plain ocean, not under landfill, a bridge or a floor.
    private readonly Func<int, bool> uncovered;

    // Null while the map has neither reef nor kelp, so a reefless sea allocates and saves nothing.
    private byte[] bytes;
    private int reefCount, kelpCount, seagrassCount;

    // Grown floor: the cells a starter or a frame turned into reef or kelp. Natural reef and kelp are never here. One set for
    // the map's life, filled in place on load, because the nursery holds a delegate to IsGrown.
    private readonly HashSet<int> grown = new();

    public SeaFloor(int cellCount, UrchinBarren urchins, Func<int, bool> uncovered)
    {
        this.cellCount = cellCount;
        this.urchins = urchins;
        this.uncovered = uncovered;
    }

    public int ReefCount => reefCount;

    public int KelpCount => kelpCount;

    public int SeagrassCount => seagrassCount;

    public int GrownCount => grown.Count;

    public IEnumerable<int> GrownCells => grown;

    // The mark the grid holds, whatever covers the cell and whether or not urchins grazed it.
    public FloorMark StoredMarkAt(int index) => bytes == null ? FloorMark.Bare : (FloorMark)bytes[index];

    // The mark where it shows: covered terrain hides it, and uncovering brings it back.
    public FloorMark MarkAt(int index) =>
        bytes == null || bytes[index] == 0 || !uncovered(index) ? FloorMark.Bare : (FloorMark)bytes[index];

    // The floor that grows on a cell now: its mark, or Bare while urchins have grazed it (barren or recovering).
    public FloorMark LiveMarkAt(int index) => urchins.IsGrazed(index) ? FloorMark.Bare : MarkAt(index);

    // The catch factor a dive over the cell gets: a grazed cell is bare floor.
    public float FloorFactor(int index) => FloorRules.FloorFactor(LiveMarkAt(index));

    // Reef, kelp or seagrass that shows and that urchins have not grazed.
    public bool Shows(int index) => MarkAt(index).IsHabitat() && !urchins.IsGrazed(index);

    // What the cell counts toward its body's reef share (FloorRules.ReefWeight): 0 unless its floor shows.
    public float ReefWeight(int index) => urchins.IsGrazed(index) ? 0f : FloorRules.ReefWeight(MarkAt(index));

    public bool IsGrown(int index) => grown.Contains(index);

    // Writes one cell's mark. Writing the mark it already holds changes nothing, not even the grown floor. Clearing a grown
    // cell drops it from the grown floor.
    public FloorChange Write(int index, FloorMark mark)
    {
        FloorMark now = StoredMarkAt(index);
        if (now == mark) return default;
        bool leftGrown = mark == FloorMark.Bare && grown.Remove(index);
        bytes ??= new byte[cellCount];
        Count(now, -1);
        Count(mark, 1);
        float wasWeight = ReefWeight(index);
        bytes[index] = (byte)mark;
        return new FloorChange { Changed = true, WasWeight = wasWeight, IsWeight = ReefWeight(index), LeftGrown = leftGrown };
    }

    // Writes `kind` and adds the cell to the grown floor, even when it already held that mark: a nursery cell restored to the
    // reef it had still counts as grown. Bare grows nothing.
    public FloorChange Grow(int index, FloorMark kind)
    {
        if (kind == FloorMark.Bare) return default;
        FloorChange change = Write(index, kind);
        grown.Add(index);
        return change;
    }

    // The grid to save: the live array, or null when it holds no reef, kelp or seagrass, so a bare sea saves nothing.
    public byte[] Bytes() => reefCount + kelpCount + seagrassCount > 0 ? bytes : null;

    // Takes a loaded grid and recounts it. A grid of the wrong length (a save from a map of another size) loads as none.
    public void LoadBytes(byte[] loaded)
    {
        bytes = loaded != null && loaded.Length == cellCount ? loaded : null;
        reefCount = kelpCount = seagrassCount = 0;
        if (bytes == null) return;
        foreach (byte b in bytes) Count((FloorMark)b, 1);
    }

    // Takes the loaded grown floor. Kept apart from LoadBytes because the owner reads the two at different points of loading.
    public void LoadGrown(IEnumerable<int> cells)
    {
        grown.Clear();
        if (cells != null) grown.UnionWith(cells);
    }

    private void Count(FloorMark mark, int by)
    {
        if (mark == FloorMark.Reef) reefCount += by;
        else if (mark.IsKelp()) kelpCount += by;
        else if (mark == FloorMark.Seagrass) seagrassCount += by;
    }
}

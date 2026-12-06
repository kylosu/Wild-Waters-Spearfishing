using Verse;

namespace Spearfishing;

// Which water the under-water art sits over (GLOSSARY: sea, lake, river). Each goes at its own render queue
// (WavesBridge.ArtQueue). One value instead of a (freshwater, lake) pair, which allowed a lake that was not fresh.
// Sea is the default, so a record not yet over any water reads as sea.
public enum WaterKind { Sea, River, Lake }

public static class WaterKinds
{
    // The water at a cell: not sea is fresh, and fresh water Living Waters draws its lake surface over is a lake, else a river.
    // Looked up where the art moves (per frame for a diver), never cached across a cell change.
    public static WaterKind At(Map map, IntVec3 cell)
    {
        if (WavesBridge.IsSea(map.terrainGrid.TerrainAt(cell))) return WaterKind.Sea;
        return WavesBridge.IsLake(map, cell) ? WaterKind.Lake : WaterKind.River;
    }

    // A lake or river: fresh water fades to a floor rather than the sea's full depth (DiveRules.FadeDepth).
    public static bool Fresh(this WaterKind kind) => kind != WaterKind.Sea;
}

using RimWorld;
using Verse;

namespace Spearfishing;

// The two spearguns, by reference (No More Waterwalking compat).
[DefOf]
public static class SpeargunDefOf
{
    public static ThingDef Spearfishing_BandSpeargun;
    public static ThingDef Spearfishing_PneumaticSpeargun;

    static SpeargunDefOf() => DefOfHelper.EnsureInitializedInCtor(typeof(SpeargunDefOf));
}

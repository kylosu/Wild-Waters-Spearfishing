using HarmonyLib;
using Verse;
using Verse.AI;

namespace Spearfishing;

// Water-feel ticket 01: on a sea trip (a dive trip or snorkeling), a step onto water takes at least DiveRules' floor of
// ticks, more under the water than at the surface, so swimmers move calmly in every mode. Vanilla's walk and amble would
// multiply the whole cost instead, and Waves' deep water, already about this slow, would crawl. Runs last, after the
// urgency and any other mod's change, and only raises the cost. Attached to Pawn_PathFollower.CostToMoveIntoCell only while a
// sea trip runs (SeaTripHooks).
internal static class Patch_SwimPace
{
    [HarmonyPriority(Priority.Last)]
    private static void Postfix(Pawn pawn, IntVec3 c, ref float __result)
    {
        if (pawn.jobs?.curDriver is not JobDriver_SeaTrip trip || pawn.Map is not { } map) return;
        if (!c.InBounds(map) || !c.GetTerrain(map).IsWater) return;
        float floor = DiveRules.MoveTicksFloor(trip.Submerged, c.x != pawn.Position.x && c.z != pawn.Position.z);
        if (__result < floor) __result = floor;
    }
}

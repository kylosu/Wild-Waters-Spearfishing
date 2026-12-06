using RimWorld;
using Verse;
using Verse.AI;

namespace Spearfishing;

// Offers a spearfishing trip to a pawn who meets the entry conditions every trip shares (SpearfishingUtility.CanStartTrip),
// to the nearest zone whose stock is worth a dive and that has a spot the pawn can reach.
public class WorkGiver_Spearfish : WorkGiver_Scanner
{
    public override bool ShouldSkip(Pawn pawn, bool forced = false) => SpearfishingUtility.SkipTrips(pawn);

    // Dive gear first (DiveKit): with a trip worth gearing up for, the pawn collects a missing piece from storage, one a job,
    // then changes into what they carry, and only then is the trip judged, with the gear on. A pawn who changed for a trip
    // they can't make changes straight back.
    public override Job NonScanJob(Pawn pawn)
    {
        bool outOfReach = false;
        Job job = DiveKit.Offer(pawn, KitTrip.Spearfish, () =>
        {
            IntVec3 spot = SpearfishingUtility.FirstSpot(pawn, out outOfReach);
            return spot.IsValid ? JobMaker.MakeJob(SpearfishingDefOf.Spearfishing_Spearfish, spot) : null;
        });
        // Otherwise a diver with a zone and nothing else to do would stand idle with no word why (ticket 28). Said after any
        // change back, as before; outOfReach stays false when the trip was never judged (a fetch, or waiting to retry).
        if (job == null && outOfReach) JobFailReason.Is("Spearfishing_ZoneTooFarToDive".Translate());
        return job;
    }
}

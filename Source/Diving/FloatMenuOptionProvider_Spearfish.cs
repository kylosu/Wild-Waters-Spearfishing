using RimWorld;
using Verse;
using Verse.AI;

namespace Spearfishing;

// Right-clicking a spearfishing zone with a colonist selected orders a spearfishing trip into that zone (the user,
// 2026-12-06). Vanilla's "Prioritize" options only come from work givers that scan cells or things, and WorkGiver_Spearfish
// hands out trips from NonScanJob, so this provider offers the order itself, worded like vanilla's.
//
// An order skips what only paces ordinary work (fetching gear from storage, the wait after a failed gear-up) but none of the
// trip's safety rules: Rest, the cold and the swim home are judged as for any trip, and so is the zone's fish stock.
public class FloatMenuOptionProvider_Spearfish : FloatMenuOptionProvider
{
    protected override bool Drafted => false;

    protected override bool Undrafted => true;

    protected override bool Multiselect => false;

    protected override bool RequiresManipulation => true;

    private static WorkGiverDef giver;

    // Found by its class: the work giver shares its defName with the job, so it can't sit beside it in SpearfishingDefOf.
    private static WorkGiverDef Giver =>
        giver ??= SpearfishingDefOf.Spearfishing.workGiversByPriority.Find(g => g.giverClass == typeof(WorkGiver_Spearfish));

    protected override bool AppliesInt(FloatMenuContext context) => context.ClickedZone is Zone_Spearfishing && WavesBridge.SpearfishingAvailable;

    protected override FloatMenuOption GetSingleOption(FloatMenuContext context)
    {
        Pawn pawn = context.FirstSelectedPawn;
        if (context.ClickedZone is not Zone_Spearfishing zone || pawn?.workSettings == null) return null;
        IntVec3 cell = context.ClickedCell;
        if (pawn.CurJobDef == SpearfishingDefOf.Spearfishing_Spearfish && pawn.jobs.curDriver is JobDriver_DiveTrip trip && trip.Zone == zone)
            return new FloatMenuOption("CannotGenericAlreadyAmCustom".Translate(Giver.gerund).CapitalizeFirst(), null);
        // Building the menu must not change the pawn's clothes, so a pawn carrying dive gear or a spear is judged for warmth
        // and reach only once the order is given and they have changed into it.
        string refusal = Refusal(pawn, zone) ?? (DiveKit.CarriesKit(pawn) ? null : Judge(pawn, zone, cell, out _));
        FloatMenuOption option = refusal != null
            ? new FloatMenuOption(Cannot(refusal), null)
            : new FloatMenuOption("PrioritizeGenericSimple".Translate(Giver.gerund).CapitalizeFirst(), () => Order(pawn, zone, cell));
        return FloatMenuUtility.DecoratePrioritizedTask(option, pawn, cell);
    }

    private static void Order(Pawn pawn, Zone_Spearfishing zone, IntVec3 cell)
    {
        bool changed = DiveKit.ChangeIn(pawn, withSpear: true);
        IntVec3 spot = IntVec3.Invalid;
        string refusal = Refusal(pawn, zone) ?? Judge(pawn, zone, cell, out spot);
        if (refusal == null)
        {
            Job job = JobMaker.MakeJob(SpearfishingDefOf.Spearfishing_Spearfish, spot);
            job.workGiverDef = Giver;
            if (pawn.jobs.TryTakeOrderedJob(job, JobTag.MiscWork)) return;
        }
        // No cooldown, unlike a failed trip from the work giver (DiveKit.GiveUp): the player may try again at once.
        if (changed) DiveKit.ChangeBack(pawn);
        if (refusal != null) Messages.Message(Cannot(refusal), pawn, MessageTypeDefOf.RejectInput, historical: false);
    }

    // What stops the order whatever the pawn wears, or null. The work type checks are vanilla's for prioritized work.
    private static string Refusal(Pawn pawn, Zone_Spearfishing zone)
    {
        WorkTypeDef work = SpearfishingDefOf.Spearfishing;
        if (pawn.WorkTypeIsDisabled(work)) return "CannotPrioritizeWorkTypeDisabled".Translate(work.gerundLabel);
        if (pawn.workSettings.GetPriority(work) == 0) return "CannotPrioritizeNotAssignedToWorkType".Translate(work.gerundLabel);
        if (!OdysseyFish.WillingToFish(pawn)) return "Spearfishing_OrderUnwilling".Translate();
        if (!DiveKit.SpearAtHand(pawn)) return "Spearfishing_OrderNoSpear".Translate();
        if (!SpearfishingUtility.RestedForATrip(pawn)) return "Spearfishing_OrderTooTired".Translate();
        if (!zone.Allowed) return "Spearfishing_ZoneNotAllowed".Translate();
        if (!zone.WorthADive) return zone.NotWorthADiveText;
        return null;
    }

    // The trip as the pawn is dressed now: the cold, then a spot they can reach and swim home from. Null when they can go.
    private static string Judge(Pawn pawn, Zone_Spearfishing zone, IntVec3 cell, out IntVec3 spot)
    {
        spot = IntVec3.Invalid;
        if (SpearfishingUtility.Spear(pawn) == null) return "Spearfishing_OrderNoSpear".Translate();
        if (DiveSafety.TooColdToStart(pawn)) return "Spearfishing_OrderTooCold".Translate();
        spot = SpearfishingUtility.OrderedSpot(pawn, zone, cell, out bool tooFar);
        if (spot.IsValid) return null;
        return tooFar ? "Spearfishing_ZoneTooFarToDive".Translate() : "NoPath".Translate();
    }

    private static string Cannot(string reason) => "CannotGenericWorkCustom".Translate(Giver.verb).CapitalizeFirst() + ": " + reason.CapitalizeFirst();
}

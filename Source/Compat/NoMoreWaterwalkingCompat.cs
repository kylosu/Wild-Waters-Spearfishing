using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using RimWorld;
using Verse;

namespace Spearfishing;

// With No More Waterwalking (satpyn.deepswimming) loaded, a pawn on deep or chest-deep water can't use any ranged verb. Spearguns
// are the dive weapon (ADR 0029), so they are exempt: only the two speargun defs, only on the game's own methods. Nothing here
// references, unpatches or calls into that mod; its Harmony ID is only a name to order against (ADR 0029). Patches are applied by
// hand and only when the mod is active, so without it nothing on Verb or VerbTracker is patched.
//
// That mod blocks three places, and each gets its own answer:
//  - Verb.TryStartCastOn (both bool overloads): a prefix that returns false. Once a prefix returns false Harmony 2 skips every
//    later bool-returning prefix, so ours runs BEFORE theirs. For a speargun's verb it takes the unpatched original through a
//    reverse patch, sets the result and returns false, which skips their prefix too.
//  - Verb.CanHitTargetFrom: a postfix. One of ours runs before theirs and records the game's answer, one runs after theirs and
//    puts that answer back for a speargun's verb.
//  - VerbTracker.GetVerbsCommands: a postfix after theirs that adds the speargun's attack command back when theirs dropped it.
public static class NoMoreWaterwalkingCompat
{
    public const string PackageId = "satpyn.deepswimming"; // also its Harmony ID

    // The game's CanHitTargetFrom answer for a speargun's verb, null when none is recorded. Per thread: targeting runs off the main thread.
    [ThreadStatic] private static bool? recorded;

    private static MethodInfo createCommand;

    public static bool Applied { get; private set; }
    // Whether the swimmer draw fix below is in place.
    public static bool DrawApplied { get; private set; }

    public static void Initialize(Harmony harmony)
    {
        if (!ModsConfig.IsActive(PackageId)) return;
        try
        {
            ApplyTo(harmony);
            Applied = true;
        }
        catch (Exception e)
        {
            RemoveOurPatches(harmony, applied);
            // A warning: spearguns just stay blocked on deep water, as that mod intends for every weapon. Not translated (developer text).
            Log.Warning($"[Spearfishing] No More Waterwalking: spearguns stay blocked in deep water because patching failed: {e}"); // not translated
        }
        try
        {
            ApplyDrawTo(harmony);
            DrawApplied = true;
        }
        catch (Exception e)
        {
            RemoveOurPatches(harmony, appliedDraw);
            // A warning: a diver at the surface is then drawn with that mod's sunk body. Not translated (developer text).
            Log.Warning($"[Spearfishing] No More Waterwalking: divers at the surface keep that mod's swimmer look because patching failed: {e}"); // not translated
        }
    }

    // Our own patch methods on the game's methods, so a half-applied set can be taken back without touching anyone else's patches.
    private static readonly List<(MethodBase target, string method)> applied = new List<(MethodBase, string)>();
    private static readonly List<(MethodBase target, string method)> appliedDraw = new List<(MethodBase, string)>();

    private static void Patch(Harmony harmony, MethodBase target, string name, string kind, bool before = false, bool after = false,
        int priority = -1, List<(MethodBase, string)> into = null)
    {
        if (target == null) throw new MissingMethodException($"target of {name}"); // not translated
        var m = Method(name, before, after);
        if (priority >= 0) m.priority = priority;
        (into ?? applied).Add((target, name));
        if (kind == "prefix") harmony.Patch(target, prefix: m);
        else harmony.Patch(target, postfix: m);
    }

    private static void RemoveOurPatches(Harmony harmony, List<(MethodBase target, string method)> list)
    {
        foreach (var (target, name) in list)
        {
            try { harmony.Unpatch(target, AccessTools.Method(typeof(NoMoreWaterwalkingCompat), name)); }
            catch (Exception) { /* nothing of ours left to remove there */ }
        }
        list.Clear();
    }

    private static HarmonyMethod Method(string name, bool before = false, bool after = false)
    {
        var m = new HarmonyMethod(typeof(NoMoreWaterwalkingCompat), name);
        if (before) m.before = new[] { PackageId };
        if (after) m.after = new[] { PackageId };
        return m;
    }

    // ---- The swimmer draw ----------------------------------------------------------------------------------------------
    // That mod redraws every standing humanlike in water as a sunk, clothed body. On a diver we flag swimming at the surface
    // (DiveVisuals.DrawsOurSwimmer) the game has already dropped the body and clothes, so its draw left a naked body under
    // our face-down head, shoulders and spear. For those pawns only, ours wins, three times over:
    //  - PawnRenderer.GetDrawParms: a postfix after theirs puts NoBody back. Body apparel, and their body material, offset and
    //    rotation, hang under the body node and go with it.
    //  - PawnRenderNodeWorker.OffsetFor: they lift the head node (their postfix is at priority 0). One of ours runs first and
    //    records the game's offset, one runs after theirs and puts it back, so the head sinks where the face-down art expects.
    //  - PawnRenderUtility.DrawEquipmentAndApparelExtras: they skip it in deep water and shift the weapon elsewhere. A prefix
    //    before theirs runs the unpatched original for our swimmer, which reaches our side spear, and skips theirs.
    // Every other pawn, and our diver ashore, wading or under the water, is drawn as that mod draws it.
    [ThreadStatic] private static bool headRecorded;
    [ThreadStatic] private static UnityEngine.Vector3 recordedHead;

    private const PawnRenderFlags OffMap = PawnRenderFlags.Portrait | PawnRenderFlags.Cache | PawnRenderFlags.Statue;

    private static void ApplyDrawTo(Harmony harmony)
    {
        Patch(harmony, AccessTools.Method(typeof(PawnRenderer), "GetDrawParms"), nameof(DrawParmsRestoreNoBody), "postfix",
            after: true, priority: Priority.Last, into: appliedDraw);

        var offsetFor = AccessTools.Method(typeof(PawnRenderNodeWorker), nameof(PawnRenderNodeWorker.OffsetFor));
        Patch(harmony, offsetFor, nameof(HeadOffsetRecord), "postfix", before: true, priority: Priority.First, into: appliedDraw);
        Patch(harmony, offsetFor, nameof(HeadOffsetRestore), "postfix", after: true, priority: Priority.Last, into: appliedDraw);

        var extras = AccessTools.Method(typeof(PawnRenderUtility), nameof(PawnRenderUtility.DrawEquipmentAndApparelExtras));
        if (extras == null) throw new MissingMethodException("PawnRenderUtility.DrawEquipmentAndApparelExtras"); // not translated
        harmony.CreateReversePatcher(extras, new HarmonyMethod(typeof(NoMoreWaterwalkingCompat), nameof(OriginalDrawExtras))).Patch();
        Patch(harmony, extras, nameof(DrawExtrasPrefix), "prefix", before: true, priority: Priority.First, into: appliedDraw);
    }

    private static void DrawParmsRestoreNoBody(ref PawnDrawParms __result)
    {
        if ((__result.flags & OffMap) == 0 && DiveVisuals.DrawsOurSwimmer(__result.pawn)) __result.flags |= PawnRenderFlags.NoBody;
    }

    private static bool OursHead(PawnRenderNode node, PawnDrawParms parms) =>
        node is PawnRenderNode_Head && (parms.flags & OffMap) == 0 && DiveVisuals.DrawsOurSwimmer(parms.pawn);

    private static void HeadOffsetRecord(PawnRenderNode node, PawnDrawParms parms, UnityEngine.Vector3 __result)
    {
        headRecorded = OursHead(node, parms);
        recordedHead = __result;
    }

    private static void HeadOffsetRestore(PawnRenderNode node, PawnDrawParms parms, ref UnityEngine.Vector3 __result)
    {
        if (headRecorded && OursHead(node, parms)) __result = recordedHead;
        headRecorded = false;
    }

    [HarmonyReversePatch(HarmonyReversePatchType.Original)]
    private static void OriginalDrawExtras(Pawn pawn, UnityEngine.Vector3 drawPos, Rot4 facing, PawnRenderFlags flags) =>
        throw new NotImplementedException("Replaced by the reverse patch"); // not translated

    private static bool DrawExtrasPrefix(Pawn pawn, UnityEngine.Vector3 drawPos, Rot4 facing, PawnRenderFlags flags)
    {
        if (!DiveVisuals.DrawsOurSwimmer(pawn)) return true;
        OriginalDrawExtras(pawn, drawPos, facing, flags);
        return false;
    }

    private static void ApplyTo(Harmony harmony)
    {
        createCommand = AccessTools.Method(typeof(VerbTracker), "CreateVerbTargetCommand")
                        ?? throw new MissingMethodException("VerbTracker.CreateVerbTargetCommand"); // not translated

        var simple = AccessTools.Method(typeof(Verb), nameof(Verb.TryStartCastOn),
            new[] { typeof(LocalTargetInfo), typeof(bool), typeof(bool), typeof(bool), typeof(bool) });
        var withDest = AccessTools.Method(typeof(Verb), nameof(Verb.TryStartCastOn),
            new[] { typeof(LocalTargetInfo), typeof(LocalTargetInfo), typeof(bool), typeof(bool), typeof(bool), typeof(bool) });
        if (simple == null || withDest == null) throw new MissingMethodException("Verb.TryStartCastOn overloads"); // not translated
        // The unpatched originals, as static stubs: the reverse patch copies the original body into the stub.
        harmony.CreateReversePatcher(simple, new HarmonyMethod(typeof(NoMoreWaterwalkingCompat), nameof(OriginalTryStartCastOn))).Patch();
        harmony.CreateReversePatcher(withDest, new HarmonyMethod(typeof(NoMoreWaterwalkingCompat), nameof(OriginalTryStartCastOnDest))).Patch();
        Patch(harmony, simple, nameof(TryStartCastOnPrefix), "prefix", before: true);
        Patch(harmony, withDest, nameof(TryStartCastOnDestPrefix), "prefix", before: true);

        var canHit = AccessTools.Method(typeof(Verb), nameof(Verb.CanHitTargetFrom));
        Patch(harmony, canHit, nameof(CanHitRecord), "postfix", before: true);
        Patch(harmony, canHit, nameof(CanHitRestore), "postfix", after: true);

        Patch(harmony, AccessTools.Method(typeof(VerbTracker), nameof(VerbTracker.GetVerbsCommands)),
            nameof(GetVerbsCommandsPostfix), "postfix", after: true);
    }

    private static bool IsSpeargun(Verb verb)
    {
        var def = verb?.EquipmentSource?.def;
        return def != null && (def == SpeargunDefOf.Spearfishing_BandSpeargun || def == SpeargunDefOf.Spearfishing_PneumaticSpeargun);
    }

    // The terrain rule No More Waterwalking blocks on (a water terrain whose def name ends in "Deep"), read from the game's own
    // terrain defs. It only narrows when our prefix takes over: any other case runs every other mod's prefixes as usual.
    private static bool OnDeepWater(Pawn pawn) => pawn != null && pawn.Spawned && IsDeepWaterCell(pawn.Position, pawn.Map);

    private static bool IsDeepWaterCell(IntVec3 cell, Map map)
    {
        if (map == null || !cell.InBounds(map)) return false;
        var terrain = cell.GetTerrain(map);
        return terrain != null && terrain.IsWater && terrain.defName.EndsWith("Deep", StringComparison.OrdinalIgnoreCase);
    }

    // Reverse patch stubs: replaced by the unpatched original method bodies.
    [HarmonyReversePatch(HarmonyReversePatchType.Original)]
    private static bool OriginalTryStartCastOn(Verb __instance, LocalTargetInfo castTarg, bool surpriseAttack, bool canHitNonTargetPawns,
        bool preventFriendlyFire, bool nonInterruptingSelfCast) => throw new NotImplementedException("Replaced by the reverse patch"); // not translated

    [HarmonyReversePatch(HarmonyReversePatchType.Original)]
    private static bool OriginalTryStartCastOnDest(Verb __instance, LocalTargetInfo castTarg, LocalTargetInfo destTarg, bool surpriseAttack,
        bool canHitNonTargetPawns, bool preventFriendlyFire, bool nonInterruptingSelfCast) => throw new NotImplementedException("Replaced by the reverse patch"); // not translated

    private static bool TryStartCastOnPrefix(Verb __instance, LocalTargetInfo castTarg, bool surpriseAttack, bool canHitNonTargetPawns,
        bool preventFriendlyFire, bool nonInterruptingSelfCast, ref bool __result)
    {
        if (!IsSpeargun(__instance) || !OnDeepWater(__instance.CasterPawn)) return true;
        __result = OriginalTryStartCastOn(__instance, castTarg, surpriseAttack, canHitNonTargetPawns, preventFriendlyFire, nonInterruptingSelfCast);
        return false;
    }

    private static bool TryStartCastOnDestPrefix(Verb __instance, LocalTargetInfo castTarg, LocalTargetInfo destTarg, bool surpriseAttack,
        bool canHitNonTargetPawns, bool preventFriendlyFire, bool nonInterruptingSelfCast, ref bool __result)
    {
        if (!IsSpeargun(__instance) || !OnDeepWater(__instance.CasterPawn)) return true;
        __result = OriginalTryStartCastOnDest(__instance, castTarg, destTarg, surpriseAttack, canHitNonTargetPawns, preventFriendlyFire, nonInterruptingSelfCast);
        return false;
    }

    private static void CanHitRecord(Verb __instance, bool __result) => recorded = IsSpeargun(__instance) ? __result : (bool?)null;

    // Only undoes a block on the root cell: it was true before their postfix, it is false now and the root is deep water. Anything else
    // that is false (range, line of sight, another mod's postfix) stays as it is. `root` is the argument that mod tests, not the pawn's cell.
    private static void CanHitRestore(Verb __instance, IntVec3 root, ref bool __result)
    {
        var seen = recorded;
        recorded = null;
        if (seen == true && !__result && IsSpeargun(__instance) && IsDeepWaterCell(root, __instance.CasterPawn?.Map)) __result = true;
    }

    private static IEnumerable<Command> GetVerbsCommandsPostfix(IEnumerable<Command> values, VerbTracker __instance)
    {
        if (!(__instance.directOwner is CompEquippable equippable)) return values;
        if (!OnDeepWater(equippable.PrimaryVerb?.CasterPawn)) return values;
        var commands = values.ToList();
        var thing = equippable.parent;
        foreach (var verb in __instance.AllVerbs)
        {
            if (!IsSpeargun(verb) || !verb.verbProps.hasStandardCommand) continue;
            if (commands.Any(c => c is Command_VerbTarget target && target.verb == verb)) continue;
            commands.Add((Command)createCommand.Invoke(__instance, new object[] { thing, verb }));
        }
        return commands;
    }
}

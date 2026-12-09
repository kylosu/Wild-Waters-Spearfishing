using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using RimWorld;
using Verse;
using Verse.AI;

namespace Spearfishing;

// The Harmony patches that only matter to a pawn on a sea trip (a dive trip or snorkeling) or floating home: the three pawn
// draw patches, the swim pace floor and the float-home guards. Each is a no-op for every other pawn, but the draw patches run
// for every drawn pawn every frame and the pace floor for every step, so they are attached only while such a trip runs and a
// colony that never dives pays nothing for them. A trip's toils are built at its start and again after a load
// (JobDriver_SeaTrip.MakeNewToils, JobDriver_FloatHome.MakeNewToils), which is where Notify_Trip attaches them. They come off
// an hour after the last trip ends, so divers going out again and again don't re-patch each time. Patching costs a few
// milliseconds, once at each switch, always on the main thread.
public static class SeaTripHooks
{
    private const int CheckInterval = 250, LingerTicks = GenDate.TicksPerHour;

    private static Harmony harmony;
    private static bool active;
    private static Game game;
    private static int lastCheck = -1, lastSeen;
    private static readonly List<JobDriver> trips = new();

    // Target, then the patch method and its kind. The patch classes carry no [HarmonyPatch], so PatchAll leaves them alone.
    private static IEnumerable<(MethodBase original, MethodInfo patch, bool prefix)> Patches()
    {
        yield return (AccessTools.Method(typeof(Pawn), nameof(Pawn.DynamicDrawPhaseAt)), AccessTools.Method(typeof(Patch_Pawn_DynamicDrawPhaseAt), "Prefix"), true);
        yield return (AccessTools.Method(typeof(PawnRenderer), "GetDrawParms"), AccessTools.Method(typeof(Patch_PawnRenderer_GetDrawParms), "Postfix"), false);
        yield return (AccessTools.Method(typeof(PawnRenderUtility), nameof(PawnRenderUtility.DrawCarriedWeapon)), AccessTools.Method(typeof(Patch_PawnRenderUtility_DrawCarriedWeapon), "Prefix"), true);
        yield return (AccessTools.Method(typeof(Pawn_PathFollower), "CostToMoveIntoCell", new[] { typeof(Pawn), typeof(IntVec3) }), AccessTools.Method(typeof(Patch_SwimPace), "Postfix"), false);
        yield return (AccessTools.Method(typeof(Pawn_JobTracker), nameof(Pawn_JobTracker.StartJob)), AccessTools.Method(typeof(Buoy.KeepSwimmingHome), "Prefix"), true);
        yield return (AccessTools.Method(typeof(Need_Rest), "CanInvoluntarilySleep"), AccessTools.Method(typeof(Buoy.NoCollapseWhileFloating), "Postfix"), false);
    }

    /// <summary>The game methods patched while active, for developer tests.</summary>
    public static IEnumerable<MethodBase> Targets
    {
        get
        {
            foreach (var (original, _, _) in Patches()) yield return original;
        }
    }

    /// <summary>The patch methods this attaches while active, for developer timing.</summary>
    public static IEnumerable<MethodInfo> PatchMethods
    {
        get
        {
            foreach (var (_, patch, _) in Patches()) yield return patch;
        }
    }

    /// <summary>True while the patches are attached.</summary>
    public static bool Active => active;

    /// <summary>Called from the mod's constructor. Attaches only the game lifecycle hooks, which run once per game.</summary>
    public static void Initialize(Harmony h)
    {
        harmony = h;
        var reset = new HarmonyMethod(typeof(SeaTripHooks), nameof(GameStarting));
        h.Patch(AccessTools.Method(typeof(Game), nameof(Game.InitNewGame)), prefix: reset);
        h.Patch(AccessTools.Method(typeof(Game), nameof(Game.LoadGame)), prefix: reset);
    }

    /// <summary>A sea trip or a float home built its toils, at its start or after a load: attaches the patches.</summary>
    public static void Notify_Trip(JobDriver driver)
    {
        if (game != Current.Game) Reset();
        if (!trips.Contains(driver)) trips.Add(driver);
        lastSeen = Find.TickManager?.TicksGame ?? 0;
        SetActive(true);
    }

    /// <summary>Called every map tick (MapComponent_FishStock): while attached, drops finished trips every few seconds and detaches an
    /// hour after the last one.</summary>
    public static void Tick()
    {
        if (!active) return;
        int now = Find.TickManager.TicksGame;
        if (now == lastCheck || now % CheckInterval != 0) return;
        lastCheck = now;
        for (int i = trips.Count - 1; i >= 0; i--)
        {
            var d = trips[i];
            if (d.pawn == null || !d.pawn.Spawned || d.pawn.jobs?.curDriver != d) trips.RemoveAt(i);
        }
        if (trips.Count > 0) lastSeen = now;
        else if (now - lastSeen >= LingerTicks) SetActive(false);
    }

    /// <summary>Attaches or detaches the patches. Does nothing when already in that state.</summary>
    public static void SetActive(bool on)
    {
        if (on == active || harmony == null) return;
        active = on;
        foreach (var (original, patch, prefix) in Patches())
        {
            if (original == null || patch == null) continue;
            if (!on) harmony.Unpatch(original, patch);
            else if (prefix) harmony.Patch(original, prefix: new HarmonyMethod(patch));
            else harmony.Patch(original, postfix: new HarmonyMethod(patch));
        }
    }

    // Before a new or loaded game builds anything, so the last game's trips don't keep the patches on.
    private static void GameStarting() => Reset();

    private static void Reset()
    {
        game = Current.Game;
        trips.Clear();
        lastCheck = -1;
        SetActive(false);
    }
}

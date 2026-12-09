using System.Collections.Generic;
using System.IO;
using System.Linq;
using RimWorld;
using RimWorldDevTests;
using UnityEngine;
using Verse;

namespace Spearfishing.DevTests;

// Waves-optional ticket 05: stills of a diver on a dive trip, taken wading, surfaced at the spot and under the water (the
// progress bar shows). Developer only, never shipped. Used by the shallow-water batch and by the visuals batch (Waves
// swimming on), so the two can be compared by eye. Each still is zoomed on the diver.
internal static class DiveStills
{
    private const float CameraSize = 7f;

    public static IEnumerable<Wait> Take(Pawn diver, string prefix, List<string> taken, System.Action each = null)
    {
        string dir = ReefBatch.RunDir();
        var wading = Wait.Until(() => diver.jobs.curDriver is JobDriver_DiveTrip { AtDiveSpot: false } && diver.Spawned && diver.Position.GetTerrain(diver.Map).IsWater, 6000, each);
        yield return wading;
        if (!wading.TimedOut) foreach (var w in Shoot(diver, dir, prefix + "-wading", taken)) yield return w;
        var surfaced = Wait.Until(() => diver.jobs.curDriver is JobDriver_DiveTrip { AtDiveSpot: true, Submerged: false }, 6000, each);
        yield return surfaced;
        if (!surfaced.TimedOut) foreach (var w in Shoot(diver, dir, prefix + "-surfaced", taken)) yield return w;
        var under = Wait.Until(() => diver.jobs.curDriver is JobDriver_DiveTrip { Submerged: true }, 6000, each);
        yield return under;
        if (!under.TimedOut)
        {
            yield return Wait.Frames(40);
            foreach (var w in Shoot(diver, dir, prefix + "-diving", taken)) yield return w;
            // A second look later in the dive, to see the bar keep up with a diver that has moved.
            yield return Wait.Frames(120);
            if (diver.jobs.curDriver is JobDriver_DiveTrip { Submerged: true })
                foreach (var w in Shoot(diver, dir, prefix + "-diving-later", taken)) yield return w;
        }
    }

    internal static IEnumerable<Wait> Shoot(Pawn diver, string dir, string name, List<string> taken)
    {
        Find.CameraDriver.SetRootPosAndSize(diver.DrawPos, CameraSize);
        yield return Wait.Frames(12);
        string path = Path.Combine(dir, name + ".png");
        ScreenCapture.CaptureScreenshot(path);
        long last = -1;
        int i = 0;
        for (; i < 600 && !BuoyLookBatch.Written(path, ref last); i++) yield return Wait.Frames(2);
        if (i < 600) taken.Add(path);
    }
}

// Waves-optional ticket 05, round 2: what a dive trip looks like in shallow-water mode, counted every tick. Wading in and out near
// the shore is the normal look and not flagged swimming; past the dive shore rule (water-feel ticket 01) it swims; at the dive spot (surfaced) the diver is drawn swimming, and face down for some of
// it; and over shallow water the dive shadow stays at full size for the whole dive.
internal sealed class SpotLookWatch
{
    public int WadingTicks, WadingNotNormal, WadingSwimming;
    public int SurfacedTicks, SurfacedSwimming, SurfacedFaceDown;
    public int ShallowDiveTicks;
    public float SmallestShallowScale = float.MaxValue;

    public void Watch(Pawn diver)
    {
        if (diver.jobs.curDriver is not JobDriver_SeaTrip trip || !diver.Spawned) return;
        if (!diver.Position.GetTerrain(diver.Map).IsWater) return;
        if (trip.Submerged)
        {
            if (WavesBridge.IsShallowWater(diver.Position.GetTerrain(diver.Map)))
            {
                ShallowDiveTicks++;
                SmallestShallowScale = Mathf.Min(SmallestShallowScale, DiveVisuals.DiveShadowScaleOf(diver));
            }
            return;
        }
        if (trip.AtDiveSpot && !trip.HeadingHome)
        {
            SurfacedTicks++;
            if (diver.Swimming) SurfacedSwimming++;
            if (DiveVisuals.LookOf(diver) == DiveVisuals.Look.FaceDown) SurfacedFaceDown++;
            return;
        }
        // Water-feel ticket 01: past the dive shore rule the diver swims out and home too (DiveVisuals.SwimsInShallowMode), so
        // only the water nearer the shore is wading.
        bool deep = SpearfishingUtility.DeepEnoughToDive(diver.Map, diver.Position);
        if (deep != lastDeep) Crossings++;
        lastDeep = deep;
        if (deep)
        {
            SwimOutTicks++;
            if (!diver.Swimming) SwimOutNotSwimming++;
            return;
        }
        WadingTicks++;
        if (DiveVisuals.LookOf(diver) != DiveVisuals.Look.Normal) WadingNotNormal++;
        if (diver.Swimming) WadingSwimming++;
    }

    public int SwimOutTicks, SwimOutNotSwimming, Crossings;
    private bool lastDeep;

    // The flag is set on the trip's tick and can lag the pather's step by a tick, at a toil change or across the shore rule.
    private int Lag => 2 + 2 * Crossings;

    // Wading never swims or leaves the normal look, swimming out past the shore rule swims, the spot swims (at the surface at
    // least some of it face down), and the shallow dive's shadow never shrank.
    public bool Holds => WadingTicks > 0 && WadingNotNormal <= Lag && WadingSwimming <= Lag && SwimOutNotSwimming <= Lag &&
                         SurfacedTicks > 0 && SurfacedSwimming >= SurfacedTicks - 3 && SurfacedFaceDown > 0 &&
                         ShallowDiveTicks > 0 && SmallestShallowScale > 0.999f;

    public string Summary =>
        $"wading {WadingTicks} ticks ({WadingNotNormal} not normal, {WadingSwimming} swimming), swimming out or home past the shore rule {SwimOutTicks} " +
        $"({SwimOutNotSwimming} not swimming, {Crossings} crossings), surfaced {SurfacedTicks} ({SurfacedSwimming} swimming, {SurfacedFaceDown} face down), " +
        $"{ShallowDiveTicks} shallow dive ticks, smallest shadow scale {SmallestShallowScale:0.000}"; // not translated
}

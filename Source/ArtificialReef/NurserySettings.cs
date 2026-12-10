using RimWorld;
using Verse;

namespace Spearfishing;

// The reef nursery's four numbers (fish recovery ticket 14, ADR 0025): the starter's and the frame's steel cost (the seagrass frame's are half the frame's) and days to grow.
// They are mod settings (SpearfishingSettings), never saved in a save. Growth time is read live by CompArtificialReef; the cost
// is written into the defs' costList by Apply, at startup and whenever a setting changes, so the Architect menu, blueprints and
// frames all show it. A frame already under construction keeps its delivered steel and, because vanilla reads costList live, then
// wants the new amount: more is asked for, and a frame that already holds enough finishes on its next work.
public static class NurserySettings
{
    public const int DefaultStarterSteel = 150, DefaultStarterDays = 15, DefaultFrameSteel = 20, DefaultFrameDays = 7;
    public const int MinSteel = 1, MaxSteel = 500, MinDays = 1, MaxDays = 60;

    // The seagrass frame costs half the frame steel, rounded up (NurseryRules). The starter is one def and one price for every kind.
    public static int SteelFor(ThingDef def) =>
        def == ArtificialReef.StarterDef ? SpearfishingMod.Settings.starterSteel
        : def == ArtificialReef.SeagrassDef ? NurseryRules.Half(SpearfishingMod.Settings.frameSteel)
        : SpearfishingMod.Settings.frameSteel;

    // Days to grow: the seagrass frame takes half the frame days and a starter planned as seagrass half the starter days, both
    // rounded up. `kind` is the starter's planned kind; the frames' defs already say it.
    public static int DaysFor(ThingDef def, FloorMark kind)
    {
        bool seagrass = kind == FloorMark.Seagrass;
        if (def == ArtificialReef.StarterDef)
            return seagrass ? NurseryRules.Half(SpearfishingMod.Settings.starterDays) : SpearfishingMod.Settings.starterDays;
        return def == ArtificialReef.SeagrassDef ? NurseryRules.Half(SpearfishingMod.Settings.frameDays) : SpearfishingMod.Settings.frameDays;
    }

    // Writes the settings' steel counts into the two defs. Cheap and idempotent. The settings window calls it when a cost changes.
    public static void Apply()
    {
        SetSteel(ArtificialReef.StarterDef, SteelFor(ArtificialReef.StarterDef));
        SetSteel(ArtificialReef.Def, SteelFor(ArtificialReef.Def));
        SetSteel(ArtificialReef.SeagrassDef, SteelFor(ArtificialReef.SeagrassDef));
    }

    private static void SetSteel(ThingDef def, int count)
    {
        if (def?.costList == null) return;
        foreach (ThingDefCountClass entry in def.costList)
            if (entry.thingDef == ThingDefOf.Steel) entry.count = count;
    }
}

[StaticConstructorOnStartup]
public static class NurserySettingsStartup
{
    static NurserySettingsStartup() => NurserySettings.Apply();
}

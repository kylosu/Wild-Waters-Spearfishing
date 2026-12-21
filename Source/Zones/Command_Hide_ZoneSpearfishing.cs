using System.Collections.Generic;
using RimWorld;
using UnityEngine;
using Verse;

namespace Spearfishing;

// The Hide toggle vanilla gives its own zones (Command_Hide_ZoneFishing and the rest, RimWorld 1.7.5041): left-click hides
// this zone, right-click shows or hides every zone or every spearfishing zone. Zone.Hidden is saved with the zone.
[StaticConstructorOnStartup]
public class Command_Hide_ZoneSpearfishing : Command_Hide
{
    private static readonly Texture2D ZoneIcon = ContentFinder<Texture2D>.Get("UI/Designators/Spearfishing_ZoneCreate");

    public Command_Hide_ZoneSpearfishing(IHideable hideable) : base(hideable)
    {
    }

    protected override IEnumerable<FloatMenuOption> GetOptions()
    {
        yield return new FloatMenuOption("ShowAllZones".Translate(), () => ToggleAll(hidden: false));
        yield return new FloatMenuOption("HideAllZones".Translate(), () => ToggleAll(hidden: true));
        foreach (FloatMenuOption option in ZoneTypeOptions<Zone_Spearfishing>("Spearfishing_ZoneGroup".Translate(), ZoneIcon))
            yield return option;
    }
}

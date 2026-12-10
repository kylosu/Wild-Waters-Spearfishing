namespace Spearfishing;

// Plain C# (no RimWorld types) so the unit tests can reach it. Seagrass is the cheap, quick kind: it costs and takes half what
// the reef setting says, rounded up, so there is no setting of its own (seagrass ticket 04).
public static class NurseryRules
{
    public static int Half(int setting) => (setting + 1) / 2;
}

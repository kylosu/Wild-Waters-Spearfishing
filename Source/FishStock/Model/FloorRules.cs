namespace Spearfishing;

// The sea floor's part in fishing (ADR 0013, ADR 0030): reef and kelp are where fish are densest and seagrass sits between them
// and bare floor, so a dive over them succeeds more often and divers head for them in that order. They never change capacity or
// stock; with fish stock management on they speed their water's regrowth by their weight (ADR 0016, FishStockModel). Plain C#,
// tested with the model.
public static class FloorRules
{
    // The catch chance's floor factor over reef and kelp (both kelp looks alike); bare floor is 1. A target for testing,
    // tuned so reef and kelp read clearly better than bare floor.
    public const float DenseFloorFactor = 1.5f;

    // Seagrass gets half reef's catch bonus (ADR 0030).
    public const float SeagrassFloorFactor = 1.25f;

    public const float BareFloorFactor = 1f;

    // How much a seagrass cell counts toward its water's reef share; reef and kelp count 1 (ADR 0030).
    public const float SeagrassReefWeight = 0.5f;

    public static float FloorFactor(FloorMark mark) =>
        mark == FloorMark.Seagrass ? SeagrassFloorFactor : mark.IsHabitat() ? DenseFloorFactor : BareFloorFactor;

    public static float ReefWeight(FloorMark mark) =>
        mark == FloorMark.Seagrass ? SeagrassReefWeight : mark.IsHabitat() ? 1f : 0f;
}

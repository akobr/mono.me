namespace _42.Platform.Journeys.AutomationTests;

// The TUnit categories of the suite; a run selects them with --treenode-filter "/**[Category=Journey]".
public static class JourneyCategories
{
    // Every journey (JourneyTest): it needs a target.
    public const string Journey = "Journey";

    // The checks of the suite itself (Checks/): plain tests that need no target.
    public const string Checks = "Checks";
}

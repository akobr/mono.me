namespace _42.Platform.Cli.Output;

// The refusals of a feature that exists but can't be used here: the deployment doesn't offer it, or the plan of the
// organization doesn't include it. The server's message names the feature, and the hint says what helps.
internal static class FeatureRefusal
{
    public const string NotOffered = "FeatureNotOffered";
    public const string NotInPlan = "FeatureNotInPlan";

    internal const string NotOfferedHint = "The operator of the platform decides this, not your project. An Administrator sees what is offered with 'sform account points get'.";

    // Also for an existing machine whose kind left the plan (a 403): it can be replaced by one with an API key.
    internal const string NotInPlanHint = "An Administrator sees the plan with 'sform account points get'. Every plan includes machines with an API key and secrets of the level Standard.";

    // Null for any other code.
    public static string? HintOf(string? errorCode)
    {
        return errorCode switch
        {
            NotOffered => NotOfferedHint,
            NotInPlan => NotInPlanHint,
            _ => null,
        };
    }
}

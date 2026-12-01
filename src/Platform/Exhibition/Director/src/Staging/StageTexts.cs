namespace _42.Platform.Exhibition.Director.Staging;

// Why nothing, or one scenario, can be played. Fixed texts: what the platform said goes to the log only.
internal static class StageTexts
{
    public const string NoMachine = "The Director has no key to the platform, so nothing can be played.";

    public const string Denied = "The platform no longer lets the Director write, so nothing can be played.";

    public const string Leaving = "The Director is leaving the stage. Try again in a moment.";

    public const string Resting = "The platform turned a write of this scenario down. It rests until the Director starts again.";
}

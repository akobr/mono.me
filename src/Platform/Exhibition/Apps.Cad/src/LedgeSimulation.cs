namespace _42.Platform.Exhibition.Apps.Cad;

// The simulation of LooneyCAD: a part is dropped off a ledge, and the tenant's configuration decides the rest. The
// worker holds the part when its kind is one that the worker scans for and it weighs enough, and lets go after the
// hang time. Then, or at once for a part that nobody held, gravity takes it where there is any, and the part drifts
// off the ledge where there is none. Nothing waits here: the result carries the times, and the SPA plays them.
internal static class LedgeSimulation
{
    // How high the ledge is, in meters. A canyon is deeper, but nobody watches a fall that long.
    public const double LedgeHeightMeters = 20;

    // The verdicts, one per way a drop can end. Fixed texts: nothing of a request is ever in one.
    public const string HeldThenFell = "The worker held it over the ledge, then let go. Gravity did the rest.";
    public const string HeldThenDrifted = "The worker held it over the ledge, then let go. Nothing pulled, so it drifted off.";
    public const string FellAtOnce = "The worker took no notice of it. It fell at once, like in a physics book.";
    public const string DriftedAtOnce = "The worker took no notice of it, and nothing pulled. It drifted off the ledge.";

    private const double MillisecondsPerSecond = 1000;

    // name: a part of the tenant's catalog. The settings are the tenant's, with the job of its JobInstance.
    public static SimulationResult Drop(string name, CadSettings settings)
    {
        var part = PartCatalog.Find(name);
        var suspended = IsHeld(part, settings.Job?.Scan);

        // No gravity in the document is no gravity. So is a negative one, which the schema of CAD refuses anyway.
        var gravity = settings.Simulation?.Gravity ?? 0;
        var falls = gravity > 0;

        return new SimulationResult(
            name,
            part.Kind,
            part.WeightKg,
            suspended,
            suspended ? Math.Max(0, settings.Job?.Suspend?.HangTimeMs ?? 0) : 0,
            falls,
            falls ? FallMs(gravity) : null,
            new Drawing(settings.Rendering?.Style, settings.Rendering?.Outlines ?? false, settings.Rendering?.SpeedLines ?? false),
            VerdictOf(suspended, falls));
    }

    // The time of a fall from the ledge, in whole milliseconds: the height is half the gravity times the square of
    // the time, so the time is the root of twice the height by the gravity. A gravity next to nothing makes a fall
    // of ages, which stays within 32 bits.
    public static int FallMs(double gravity)
    {
        var milliseconds = Math.Round(Math.Sqrt(2 * LedgeHeightMeters / gravity) * MillisecondsPerSecond, MidpointRounding.AwayFromZero);

        return milliseconds >= int.MaxValue ? int.MaxValue : (int)milliseconds;
    }

    public static string VerdictOf(bool suspended, bool falls)
    {
        return (suspended, falls) switch
        {
            (true, true) => HeldThenFell,
            (true, false) => HeldThenDrifted,
            (false, true) => FellAtOnce,
            (false, false) => DriftedAtOnce,
        };
    }

    // A JobInstance without a minimum weight holds every object of a kind on its list. A tenant without a worker, or
    // one whose JobInstance could not be read, holds nothing.
    private static bool IsHeld(Part part, JobScanSettings? scan)
    {
        return scan?.Objects is { } objects
            && objects.Contains(part.Kind, StringComparer.Ordinal)
            && part.WeightKg >= (scan.MinWeightKg ?? 0);
    }
}

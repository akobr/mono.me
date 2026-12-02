namespace _42.Platform.Exhibition.Apps.Cad;

// What LooneyCAD knows of its parts. The configuration says which parts a tenant has (cad.catalogParts), by name; this
// table says what kind of object each one is and what it weighs, which is what the worker's scan asks. A part that a
// configuration adds and the table does not know is some other, light thing.
internal static class PartCatalog
{
    public const string OtherKind = "other";

    private static readonly Part Other = new(OtherKind, 1);

    private static readonly Dictionary<string, Part> Parts = new(StringComparer.Ordinal)
    {
        ["anvil-1t"] = new Part("anvil", 1_000),
        ["anvil-10t"] = new Part("anvil", 10_000),
        ["anvil-100t"] = new Part("anvil", 100_000),
        ["grand-piano"] = new Part("piano", 480),
        ["safe"] = new Part("safe", 900),

        // Just add water. Until then it is a pebble in a box: a boulder by its kind, and nothing by its weight.
        ["dehydrated-boulder"] = new Part("boulder", 2),
    };

    // The names that the table knows, for the test that holds the table against the data set.
    public static IReadOnlyCollection<string> Names => Parts.Keys;

    public static Part Find(string name)
    {
        return Parts.GetValueOrDefault(name, Other);
    }
}

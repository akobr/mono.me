namespace _42.Platform.UI.Admin.AutomationTests.Narration;

// A test of Tests/ as TestNarration read it: its file (below Tests/) and line, area, class, method, case ids and steps;
// the hash of its source's tokens, and whether it runs on the phone layout only. A method with variants in the JSON
// models of its class is one test per variant: Variant is its $name, Skipped is true with a $skip, and its cases are its
// $case alone when it has one.
public sealed record NarratedTest(string File, int Line, string Area, string Class, string Method, IReadOnlyList<string> Cases, IReadOnlyList<NarratedStep> Steps)
{
    // "<Class>.<Method>": the test's method, as recording-selection.json and the source graph name it.
    public string MethodName => $"{Class}.{Method}";

    // "<Class>.<Method>", or "<Class>.<Method>(<variant>)" for a variant.
    public string Name => Variant is null ? MethodName : $"{MethodName}({Variant})";

    public bool IsNarrated => Steps.Count > 0;

    // The $name of the variant of the class's JSON models; null for a test without them.
    public string? Variant { get; init; }

    // The variant has a $skip, so no run records it.
    public bool Skipped { get; init; }

    // The hash of the C# alone: the method's tokens with the class's links and constants it uses.
    public string MethodHash { get; init; } = string.Empty;

    // MethodHash for a test without models; for a variant, also its model's hash and its $case.
    public string SourceHash { get; init; } = string.Empty;

    public bool Phone { get; init; }

    // The [TestCase] links of the test without an id ([TestCase("")]): not in Cases, reported by the check.
    public int BlankCases { get; init; }
}

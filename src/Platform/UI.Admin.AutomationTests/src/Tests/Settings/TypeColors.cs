namespace _42.Platform.UI.Admin.AutomationTests.Tests.Settings;

// The light colors that the tests of the annotation types expect in the CSS variable --st-<code> (every profile uses the
// light scheme): of a picked color by its label in the editor, and the built-in one of a type by its code. Only those that
// the models use.
internal static class TypeColors
{
    public static string Picked(string label)
    {
        return label switch
        {
            "Red" => "#b91c1c",
            "Gray" => "#52525b",
            _ => throw new ArgumentException($"The expected color of '{label}' is not known; add it to TypeColors.", nameof(label)),
        };
    }

    // Execution is emerald, Unit fuchsia.
    public static string BuiltIn(string code)
    {
        return code switch
        {
            "exe" => "#047857",
            "unt" => "#a21caf",
            _ => throw new ArgumentException($"The built-in color of '{code}' is not known; add it to TypeColors.", nameof(code)),
        };
    }
}

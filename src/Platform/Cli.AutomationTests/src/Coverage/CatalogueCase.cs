using System.Globalization;

namespace _42.Platform.Cli.AutomationTests.Coverage;

// One row of the catalogue (docs/Platform/Cli.AutomationTests/test-cases.md).
public sealed record CatalogueCase
{
    public required string Reference { get; init; }

    // The target of the reference's link, the case file of repository mode relative to the catalogue
    // ("[SCH-TYP-06](cases/Schemas/SchemaRestoreTests/SCH-TYP-06.md)"); null for a reference without a link.
    public string? CaseFileLink { get; init; }

    // The Testiny id as written (a number); empty for a case that only its case file has.
    public required string Testiny { get; init; }

    public required string Title { get; init; }

    // Elementary, High, Medium or Low.
    public required string Priority { get; init; }

    // Any, Reader, Contributor, Editor, Secrets, Admin, Owner or Machine.
    public required string Role { get; init; }

    // U, F, M, T, E, P and X:<Feature>; empty for U alone.
    public required IReadOnlyList<string> Modes { get; init; }

    // The tokens of the Covers column, in order.
    public required IReadOnlyList<string> Covers { get; init; }

    // The planned (or existing) test method.
    public required string Method { get; init; }

    // The $name of the method's variant in the JSON models of its class ("Schema_Restore(type)" in the Test cell); null for
    // a plain test.
    public string? Variant { get; init; }

    public required CatalogueSection Section { get; init; }

    // The title of the sub-folder heading ("Device Code").
    public required string SubFolder { get; init; }

    // The test class: the one the Test cell names ("SchemaRestoreTests.Schema_Restore(type)", only a variant names one),
    // else the one of the sub-folder heading ("DeviceCodeSignInTests").
    public required string ClassName { get; init; }

    public required int Line { get; init; }

    public long? TestinyId => long.TryParse(Testiny, NumberStyles.None, CultureInfo.InvariantCulture, out var id) ? id : null;

    // Whether the Testiny cell is empty: the case is only in its case file.
    public bool HasNoTestiny => Testiny.Length == 0;

    // The id a test links the case by ([TestCase], a variant's $case): the Testiny id, or the reference of a case that
    // only its case file has.
    public string CaseId => HasNoTestiny ? Reference : Testiny;

    // What CaseId is, in a message: "Testiny id" or "reference".
    public string CaseIdName => HasNoTestiny ? "reference" : "Testiny id";

    // CaseId as a test writes it: 491 for a Testiny id, "SCH-TYP-06" (quoted) for a reference.
    public string CaseIdLiteral => HasNoTestiny ? $"\"{Reference}\"" : Testiny;

    // The test as the key test of its case file names it: <Class>.<Method>, or <Class>.<Method>(<variant>).
    public string CaseFileTest => $"{ClassName}.{Name}";

    // The path of its case file below the cases folder: <folder of Tests>/<class>/<reference>.md.
    public string CaseFilePath => $"{Section.FolderName}/{ClassName}/{Reference}.md";

    // The full name of the test class: _42.Platform.Cli.AutomationTests.Tests.<Folder>.<Class>.
    public string ClassFullName => $"{CatalogueTests.TestsNamespace}.{Section.FolderName}.{ClassName}";

    // The test as TUnit names it: the method, or "<Method>(<variant>)" for a variant.
    public string Name => Variant is null ? Method : $"{Method}({Variant})";

    // "Tests/SignIn/DeviceCodeSignInTests.DeviceCode_SignIn_ShowsAccount", "Tests/Schemas/SchemaRestoreTests.Schema_Restore(type)".
    public string Test => $"{Section.Folder}/{ClassName}.{Name}";

    // The features of the X:<Feature> modes.
    public IReadOnlyList<string> Features => [.. Modes.Where(mode => mode.StartsWith("X:", StringComparison.Ordinal)).Select(mode => mode[2..].Trim())];

    public bool HasMode(string mode) => Modes.Contains(mode, StringComparer.Ordinal);

    public override string ToString()
    {
        return HasNoTestiny ? Reference : $"{Reference} ({Testiny})";
    }
}

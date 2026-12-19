using _42.Platform.Cli.AutomationTests.Coverage;
using _42.Testing.UI.Automation;
using _42.Testing.UI.Automation.Reporting.Repository;

namespace _42.Platform.Cli.AutomationTests.SelfTests;

// The rules between the catalogue and the case files of repository mode on rows and files built by hand (no catalogue,
// no cases folder): a reference that links its case file and an empty Testiny cell (the case only in its file, linked
// by its reference), the problems of a row's Testiny cell and link (CatalogueCaseFiles.RowProblems), the files that no
// row has (Orphans), the differences between a row and its file (Compare), and the export's case file
// (CaseFileExport): its front matter and body read back by the repository's parser as the row and the Testiny case,
// its quoted values, and the precondition without the lines of the row's columns.
[Category(CliCategories.SelfTest)]
public sealed class CaseFileRulesSelfTests
{
    private const string FileOfOne = "Self/SelfTests/SLF-TST-01.md";

    [Test]
    public async Task Catalogue_LinkedReference_AndAnEmptyTestinyCell()
    {
        var catalogue = Catalogue.Parse(string.Join('\n', new[]
        {
            "| [Self](#self) | `Tests/Self` | 2 |",
            "## Self",
            "### Plain (`SelfTests`)",
            "| [SLF-TST-01](cases/Self/SelfTests/SLF-TST-01.md) |  | only in its file | Medium | Any | | `set` | `Plain_Test` |",
            "| [SLF-TST-02](cases/Self/SelfTests/SLF-TST-02.md) | 2 | in both | High | Owner | P | `get` | `Plain_Test(one)` |",
        }));

        await Assert.That(catalogue.Problems).IsEmpty();
        var (fileOnly, both) = (catalogue.Cases[0], catalogue.Cases[1]);
        await Assert.That(fileOnly.Reference).IsEqualTo("SLF-TST-01");
        await Assert.That(fileOnly.CaseFileLink).IsEqualTo("cases/Self/SelfTests/SLF-TST-01.md");
        await Assert.That(fileOnly.HasNoTestiny).IsTrue();
        await Assert.That(fileOnly.TestinyId).IsNull();
        await Assert.That(fileOnly.CaseId).IsEqualTo("SLF-TST-01");
        await Assert.That(fileOnly.CaseIdName).IsEqualTo("reference");
        await Assert.That(fileOnly.ToString()).IsEqualTo("SLF-TST-01");
        await Assert.That(fileOnly.CaseFilePath).IsEqualTo(FileOfOne);
        await Assert.That(fileOnly.CaseFileTest).IsEqualTo("SelfTests.Plain_Test");
        await Assert.That(CaseFiles.LinkOf(fileOnly)).IsEqualTo("cases/Self/SelfTests/SLF-TST-01.md");

        // The test of a case only in its file links it by its reference.
        await Assert.That(string.Join(' ', CatalogueTests.ExpectedAttributes(fileOnly))).IsEqualTo("[Test] [TestCase(\"SLF-TST-01\")] [UserRole(Role.Any)]");

        await Assert.That(both.CaseId).IsEqualTo("2");
        await Assert.That(both.CaseIdName).IsEqualTo("Testiny id");
        await Assert.That(both.ToString()).IsEqualTo("SLF-TST-02 (2)");
        await Assert.That(both.CaseFileTest).IsEqualTo("SelfTests.Plain_Test(one)");
    }

    [Test]
    public async Task RowProblems_TheTestinyCellAndTheLink()
    {
        var files = Files(
            (FileOfOne, CaseFileExport.Render(Row() with { Testiny = string.Empty }, null, Steps())),
            ("Self/SelfTests/SLF-TST-04.md", "no front matter"));
        var link = "cases/" + FileOfOne;

        // A case only in its file, linked; a broken file is still the row's file (its problems are Validate's).
        await Assert.That(CatalogueCaseFiles.RowProblems(Row() with { Testiny = string.Empty, CaseFileLink = link }, files)).IsEmpty();
        await Assert.That(CatalogueCaseFiles.RowProblems(Row("SLF-TST-04") with { Testiny = string.Empty, CaseFileLink = "cases/Self/SelfTests/SLF-TST-04.md" }, files)).IsEmpty();

        // A case in Testiny only.
        await Assert.That(CatalogueCaseFiles.RowProblems(Row("SLF-TST-03"), files)).IsEmpty();

        await Assert.That(CatalogueCaseFiles.RowProblems(Row("SLF-TST-09") with { Testiny = string.Empty }, files).Single())
            .IsEqualTo("SLF-TST-09: the Testiny cell is empty, and the case has no case file (cases/Self/SelfTests/SLF-TST-09.md); a row names its Testiny case, or its case file has the case (line 1).");
        await Assert.That(CatalogueCaseFiles.RowProblems(Row("SLF-TST-03") with { Testiny = "TC-3" }, files).Single())
            .IsEqualTo("SLF-TST-03: the Testiny id 'TC-3' is not a number (line 1).");
        await Assert.That(CatalogueCaseFiles.RowProblems(Row() with { CaseFileLink = "cases/Other/SLF-TST-01.md" }, files).Single())
            .IsEqualTo("SLF-TST-01: the reference links cases/Other/SLF-TST-01.md; the case file of the row is cases/Self/SelfTests/SLF-TST-01.md (line 1).");
        await Assert.That(CatalogueCaseFiles.RowProblems(Row("SLF-TST-03") with { CaseFileLink = "cases/Self/SelfTests/SLF-TST-03.md" }, files).Single())
            .IsEqualTo("SLF-TST-03: the reference links cases/Self/SelfTests/SLF-TST-03.md, which does not exist (line 1).");
        await Assert.That(CatalogueCaseFiles.RowProblems(Row(), files).Single())
            .IsEqualTo("SLF-TST-01: the case has a case file (cases/Self/SelfTests/SLF-TST-01.md), and the reference does not link it; write [SLF-TST-01](cases/Self/SelfTests/SLF-TST-01.md) (line 1).");
    }

    [Test]
    public async Task Orphans_TheFilesThatNoRowHas()
    {
        var catalogue = Catalogue.Parse(string.Join('\n', new[]
        {
            "| [Self](#self) | `Tests/Self` | 1 |",
            "## Self",
            "### Plain (`SelfTests`)",
            "| [SLF-TST-01](cases/Self/SelfTests/SLF-TST-01.md) | 1 | a row | Medium | Any | | `set` | `Plain_Test` |",
        }));
        var files = Files(
            (FileOfOne, CaseFileExport.Render(Row(), null, Steps())),
            ("Self/SelfTests/SLF-TST-05.md", CaseFileExport.Render(Row("SLF-TST-05"), null, Steps())),
            ("Self/SelfTests/SLF-TST-06.md", "no front matter"));

        await Assert.That(CatalogueCaseFiles.Orphans(catalogue, files)).IsEquivalentTo(new[]
        {
            $"Self/SelfTests/SLF-TST-05.md: the case SLF-TST-05 is no row of {Catalogue.RelativePath}; a case file is the case of a row, whose reference is its id.",
            $"Self/SelfTests/SLF-TST-06.md: the case SLF-TST-06 is no row of {Catalogue.RelativePath}; a case file is the case of a row, whose reference is its id.",
        });
    }

    [Test]
    public async Task Compare_TheRowAndItsFile()
    {
        var row = Row() with { Modes = ["P", "X:Byok"], Role = "Owner", Covers = ["set", "-f", "--format=json"] };
        await Assert.That(CatalogueCaseFiles.Compare(row, Case(FileOfOne, CaseFileExport.Render(row, null, Steps())))).IsEmpty();

        var other = Case("Self/OtherTests/SLF-TST-02.md", string.Join('\n', new[]
        {
            "---",
            "id: SLF-TST-02",
            "title: Another title",
            "priority: Low",
            "test: SelfTests.Other_Test",
            "links:",
            "  testiny: 8",
            "role: Reader",
            "modes: [F]",
            "covers: [get]",
            "---",
            string.Empty,
            "## Steps",
            string.Empty,
            "1. Run it.",
        }));
        var differences = CatalogueCaseFiles.Compare(row, other);

        await Assert.That(differences.Select(difference => difference[..difference.IndexOf(':', StringComparison.Ordinal)])).IsEquivalentTo(new[]
        {
            "id", "place", "title", "priority", "role", "modes", "covers", "test", "links",
        });
        await Assert.That(differences).Contains("place: the file is cases/Self/OtherTests/SLF-TST-02.md, the row's case file is cases/Self/SelfTests/SLF-TST-01.md.");
        await Assert.That(differences).Contains("modes: the file has [F], the row [P, X:Byok].");
        await Assert.That(differences).Contains("links: the file's testiny alias is 8, the row's Testiny id is 1 (links: { testiny: 1 }).");

        // A case only in its file has no testiny alias.
        await Assert.That(CatalogueCaseFiles.Compare(row with { Testiny = string.Empty }, Case(FileOfOne, CaseFileExport.Render(row, null, Steps()))).Single())
            .IsEqualTo("links: the file has the testiny alias 1, the row no Testiny id.");
        await Assert.That(CatalogueCaseFiles.Compare(row, Case(FileOfOne, CaseFileExport.Render(row with { Testiny = string.Empty }, null, Steps()))).Single())
            .IsEqualTo("links: the file's testiny alias is missing, the row's Testiny id is 1 (links: { testiny: 1 }).");
    }

    // The export's file reads back as the row and the Testiny case: values YAML would read otherwise are quoted, the
    // lines of a cell are lines of its step (read back joined by a space), and a line of the precondition that would be
    // a heading is escaped.
    [Test]
    public async Task Render_ReadsBackAsTheRowAndTheCase()
    {
        var row = Row() with
        {
            Title = "A \"quoted\" title: with a colon",
            Priority = "High",
            Role = "Owner",
            Modes = ["P", "X:Byok"],
            Covers = ["restore", "arg0", "-f", "--format=json", "arg0=public", "null", "a b", "[x]"],
            Method = "Schema_Restore",
            Variant = "type",
            ClassName = "SchemaRestoreTests",
        };
        const string preconditions = "One `code` line.\n\nA second paragraph\nwith two lines.\n\n# not a heading";
        TestCaseStep[] steps =
        [
            new(1, "Run `sform schema restore`\nthen look.", "It prints `'<rst>'`."),
            new(2, "Check it.", null),
        ];

        var text = CaseFileExport.Render(row, preconditions, steps);
        await Assert.That(CaseFileExport.Check(row, text, preconditions, steps)).IsEmpty();
        await Assert.That(text).Contains("title: \"A \\\"quoted\\\" title: with a colon\"\n");
        await Assert.That(text).Contains("test: SchemaRestoreTests.Schema_Restore(type)\nlinks:\n  testiny: 1\n");
        await Assert.That(text).Contains("modes: [P, \"X:Byok\"]\n");
        await Assert.That(text).Contains("covers: [restore, arg0, -f, --format=json, arg0=public, \"null\", \"a b\", \"[x]\"]\n");
        await Assert.That(text).EndsWith("## Steps\n\n1. Run `sform schema restore`\n   then look.\n   Expected: It prints `'<rst>'`.\n2. Check it.\n");

        var file = RepositoryCaseParser.Parse(text, "Self/SchemaRestoreTests/SLF-TST-01.md");
        await Assert.That(file.IsValid).IsTrue();
        await Assert.That(file.Case!.Title).IsEqualTo(row.Title);
        await Assert.That(file.Case.List("covers")).IsEquivalentTo(row.Covers);
        await Assert.That(file.Case.Preconditions).IsEqualTo("One `code` line.\n\nA second paragraph\nwith two lines.\n\n\\# not a heading");
        await Assert.That(file.Case.Steps).IsEquivalentTo(new[]
        {
            new TestCaseStep(1, "Run `sform schema restore` then look.", "It prints `'<rst>'`."),
            new TestCaseStep(2, "Check it.", null),
        });

        // Without a Testiny id and a precondition: no links and no ## Preconditions.
        var fileOnly = CaseFileExport.Render(row with { Testiny = string.Empty }, null, steps);
        await Assert.That(fileOnly).DoesNotContain("links:");
        await Assert.That(fileOnly).DoesNotContain("## Preconditions");
        await Assert.That(CaseFileExport.Check(row with { Testiny = string.Empty }, fileOnly, null, steps)).IsEmpty();

        // A step whose lines differ from what the file reads back is a problem of the check.
        await Assert.That(CaseFileExport.Check(row, text, preconditions, [steps[0]]).Single()).StartsWith("the steps read back differ from the Testiny case's: ");

        await Assert.That(CaseFileExport.Scalar("Elementary")).IsEqualTo("Elementary");
        await Assert.That(CaseFileExport.Scalar("null")).IsEqualTo("\"null\"");
        await Assert.That(CaseFileExport.Scalar("a: b")).IsEqualTo("\"a: b\"");
        await Assert.That(CaseFileExport.Flow([])).IsEqualTo("[]");
    }

    // The precondition of Testiny's cases starts with the reference line and ends with the Covers and Automated lines,
    // which the front matter has from the row: they are left out, and where Testiny's copy differs from the row (a stale
    // test, other covers or role) a note says so. Mode U is no mode in the catalogue.
    [Test]
    public async Task Preconditions_LeaveOutTheColumnsOfTheRow()
    {
        var row = Row() with { Role = "Owner", Modes = ["P"], Covers = ["set", "-f"] };
        var notes = new List<string>();

        var current = CaseFileExport.Preconditions(row, "**Reference** `SLF-TST-01` · **Role** Owner · **Mode** P\n\nA project with a type.\n\n**Covers** `set`, `-f`\n\nAutomated: `SelfTests.Plain_Test`", notes);
        await Assert.That(current).IsEqualTo("A project with a type.");
        await Assert.That(notes).IsEmpty();

        var stale = CaseFileExport.Preconditions(row with { Modes = [] }, "**Reference** `SLF-TST-01` · **Role** Reader · **Mode** U\n\nText one.\n\nText two\non two lines.\n\n**Covers** `set`\n\nAutomated: `SelfTests.Old_Test`", notes);
        await Assert.That(stale).IsEqualTo("Text one.\n\nText two\non two lines.");
        await Assert.That(notes).IsEquivalentTo(new[]
        {
            "the Testiny reference line says the role Reader, the row Owner.",
            "the Testiny Covers line lists set; the row (and the file) set, -f.",
            "the Testiny Automated line names SelfTests.Old_Test; the row's (and the file's) test is SelfTests.Plain_Test.",
        });

        notes.Clear();
        await Assert.That(CaseFileExport.Preconditions(row, "**Reference** `SLF-TST-02` · **Role** Owner · **Mode** M\n\n**Covers** `set`, `-f`", notes)).IsNull();
        await Assert.That(notes).IsEquivalentTo(new[]
        {
            "the Testiny reference line names SLF-TST-02, the row is SLF-TST-01.",
            "the Testiny reference line says the modes M, the row P.",
        });
        await Assert.That(CaseFileExport.Preconditions(row, "  ", notes)).IsNull();
        await Assert.That(CaseFileExport.Preconditions(row, null, notes)).IsNull();
    }

    [Test]
    public async Task FindSection_ByItsNameOrFolder()
    {
        var catalogue = Catalogue.Parse(string.Join('\n', new[]
        {
            "| [Sign-in](#sign-in) | `Tests/SignIn` | 0 |",
            "| [Schemas](#schemas) | `Tests/Schemas` | 0 |",
        }));

        await Assert.That(CaseFileExport.FindSection(catalogue, "schemas")?.FolderName).IsEqualTo("Schemas");
        await Assert.That(CaseFileExport.FindSection(catalogue, "SignIn")?.Name).IsEqualTo("Sign-in");
        await Assert.That(CaseFileExport.FindSection(catalogue, " Sign-in ")?.Name).IsEqualTo("Sign-in");
        await Assert.That(CaseFileExport.FindSection(catalogue, "Machines")).IsNull();
        await Assert.That(CaseFileExport.FindSection(catalogue, null)).IsNull();
    }

    private static CatalogueCase Row(string reference = "SLF-TST-01")
    {
        return new CatalogueCase
        {
            Reference = reference,
            Testiny = reference[^1..],
            Title = "A self test row",
            Priority = "Medium",
            Role = "Any",
            Modes = [],
            Covers = ["set"],
            Method = "Plain_Test",
            Section = new CatalogueSection("Self", "Tests/Self", 1),
            SubFolder = "Plain",
            ClassName = "SelfTests",
            Line = 1,
        };
    }

    private static TestCaseStep[] Steps()
    {
        return [new TestCaseStep(1, "Run it.", "It runs.")];
    }

    private static RepositoryCase Case(string path, string text)
    {
        return RepositoryCaseParser.Parse(text, path).Case ?? throw new InvalidOperationException($"{path} does not parse.");
    }

    private static RepositoryCaseCatalog Files(params (string Path, string Text)[] files)
    {
        return new RepositoryCaseCatalog("cases", exists: true, [.. files.Select(file => RepositoryCaseParser.Parse(file.Text, file.Path))]);
    }
}

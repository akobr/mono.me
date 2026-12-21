using _42.Testing.UI.Automation.Reporting.Repository.UnitTests.Fakes;
using _42.Testing.UI.Automation.Reporting.Repository.UnitTests.Samples.Tests.Schemas;

namespace _42.Testing.UI.Automation.Reporting.Repository.UnitTests;

public sealed class RepositoryCasesTests
{
    private static readonly ITestManagementProvider[] Systems = [new NumericSystem(), RepositoryProvider.Instance];

    private static readonly RepositoryTest RestoreType = new("Schemas", "SchemaRestoreTests", "Schema_Restore", "type", [new TestCaseLink("491", null)]);

    [Fact]
    public void Validate_OfWellFormedFiles_HasNoProblem()
    {
        var files = CaseFiles.Folder(
            (CaseFiles.ExamplePath, CaseFiles.Example),
            ("Schemas/SchemaListTests/SCH-LST-01.md", CaseFiles.Case("SCH-LST-01", "SchemaListTests.Schema_List")));
        var tests = new[]
        {
            RestoreType,
            new RepositoryTest("Schemas", "SchemaListTests", "Schema_List", null, [new TestCaseLink("SCH-LST-01", null)]),
            new RepositoryTest("Schemas", "SchemaListTests", "Schema_Other", null, [new TestCaseLink("492", null)]),
        };

        RepositoryCases.Validate(CaseFiles.Root, tests, Systems, files).ShouldBeEmpty();
    }

    [Fact]
    public void Validate_RefusesAFileThatDoesNotParse_WithItsLine()
    {
        var files = CaseFiles.Folder(("Schemas/SchemaListTests/SCH-LST-01.md", "---\nid: SCH-LST-01\ntitle: A case\ntest: SchemaListTests.Schema_List\n---\n\n## Steps\n\n2. Run it.\n"));
        var tests = new[] { new RepositoryTest("Schemas", "SchemaListTests", "Schema_List", null, [new TestCaseLink("SCH-LST-01", null)]) };

        RepositoryCases.Validate(CaseFiles.Root, tests, Systems, files).ShouldBe(["Schemas/SchemaListTests/SCH-LST-01.md, line 9: the steps are numbered from 1, and the first is 2."]);
    }

    [Fact]
    public void Validate_RefusesAnIdThatIsNotItsFileName()
    {
        var files = CaseFiles.Folder(("Schemas/SchemaListTests/SCH-LST-02.md", CaseFiles.Case("SCH-LST-01", "SchemaListTests.Schema_List")));
        var tests = new[] { new RepositoryTest("Schemas", "SchemaListTests", "Schema_List", null, [new TestCaseLink("SCH-LST-01", null)]) };

        RepositoryCases.Validate(CaseFiles.Root, tests, Systems, files)
            .ShouldBe(["Schemas/SchemaListTests/SCH-LST-02.md: the id is SCH-LST-01, and a case file is named after its id: SCH-LST-01.md."]);
    }

    [Fact]
    public void Validate_RefusesADuplicateId()
    {
        var files = CaseFiles.Folder(
            ("Schemas/SchemaListTests/SCH-LST-01.md", CaseFiles.Case("SCH-LST-01", "SchemaListTests.Schema_List")),
            ("Schemas/SchemaOtherTests/SCH-LST-01.md", CaseFiles.Case("SCH-LST-01", "SchemaOtherTests.Schema_Other")));
        var tests = new[]
        {
            new RepositoryTest("Schemas", "SchemaListTests", "Schema_List", null, [new TestCaseLink("SCH-LST-01", null)]),
            new RepositoryTest("Schemas", "SchemaOtherTests", "Schema_Other", null, [new TestCaseLink("SCH-LST-01", null)]),
        };

        RepositoryCases.Validate(CaseFiles.Root, tests, Systems, files)
            .ShouldBe(["SCH-LST-01 is the id of 2 files: Schemas/SchemaListTests/SCH-LST-01.md, Schemas/SchemaOtherTests/SCH-LST-01.md."]);
    }

    [Fact]
    public void Validate_RefusesADuplicateAlias_InTheSystemsCanonicalForm()
    {
        var files = CaseFiles.Folder(
            ("Schemas/SchemaListTests/SCH-LST-01.md", CaseFiles.Case("SCH-LST-01", "SchemaListTests.Schema_List", "{ testiny: 491 }")),
            ("Schemas/SchemaListTests/SCH-LST-02.md", CaseFiles.Case("SCH-LST-02", "SchemaListTests.Schema_Other", "{ Testiny: TC-491 }")));
        var tests = new[]
        {
            new RepositoryTest("Schemas", "SchemaListTests", "Schema_List", null, [new TestCaseLink("SCH-LST-01", null)]),
            new RepositoryTest("Schemas", "SchemaListTests", "Schema_Other", null, [new TestCaseLink("SCH-LST-02", null)]),
        };

        RepositoryCases.Validate(CaseFiles.Root, tests, Systems, files)
            .ShouldBe(["The testiny alias 491 is in 2 cases: SCH-LST-01 (Schemas/SchemaListTests/SCH-LST-01.md), SCH-LST-02 (Schemas/SchemaListTests/SCH-LST-02.md)."]);
    }

    // A link finds a case by the alias alone, so [TestCase(491)] would find the first of the two.
    [Fact]
    public void Validate_RefusesAnAliasOfTwoCasesInTwoSystems()
    {
        var files = CaseFiles.Folder(
            ("Schemas/SchemaListTests/SCH-LST-01.md", CaseFiles.Case("SCH-LST-01", "SchemaListTests.Schema_List", "{ testiny: 491, jira: 491 }")),
            ("Schemas/SchemaListTests/SCH-LST-02.md", CaseFiles.Case("SCH-LST-02", "SchemaListTests.Schema_Other", "{ testrail: 491 }")));
        var tests = new[]
        {
            new RepositoryTest("Schemas", "SchemaListTests", "Schema_List", null, [new TestCaseLink("SCH-LST-01", null)]),
            new RepositoryTest("Schemas", "SchemaListTests", "Schema_Other", null, [new TestCaseLink("SCH-LST-02", null)]),
        };

        RepositoryCases.Validate(CaseFiles.Root, tests, Systems, files)
            .ShouldBe(["The alias 491 is in several systems for different cases, so a link of it finds only the first: SCH-LST-01 (testiny, Schemas/SchemaListTests/SCH-LST-01.md), SCH-LST-01 (jira, Schemas/SchemaListTests/SCH-LST-01.md), SCH-LST-02 (testrail, Schemas/SchemaListTests/SCH-LST-02.md)."]);
    }

    [Fact]
    public void Validate_RefusesAnAliasThatIsTheIdOfAnotherCase()
    {
        var files = CaseFiles.Folder(
            ("Schemas/SchemaListTests/SCH-LST-01.md", CaseFiles.Case("SCH-LST-01", "SchemaListTests.Schema_List", "{ jira: SCH-LST-02 }")),
            ("Schemas/SchemaListTests/SCH-LST-02.md", CaseFiles.Case("SCH-LST-02", "SchemaListTests.Schema_Other")));
        var tests = new[]
        {
            new RepositoryTest("Schemas", "SchemaListTests", "Schema_List", null, [new TestCaseLink("SCH-LST-01", null)]),
            new RepositoryTest("Schemas", "SchemaListTests", "Schema_Other", null, [new TestCaseLink("SCH-LST-02", null)]),
        };

        RepositoryCases.Validate(CaseFiles.Root, tests, Systems, files)
            .ShouldBe(["Schemas/SchemaListTests/SCH-LST-01.md: the jira alias SCH-LST-02 is the id of the case of Schemas/SchemaListTests/SCH-LST-02.md, so a link of it finds that case."]);
    }

    [Fact]
    public void Validate_RefusesAnIdThatAnotherSystemReads_AndAnAliasThatIsNoIdOfItsSystem()
    {
        var files = CaseFiles.Folder(("Access/AccessTests/ACC-06.md", CaseFiles.Case("ACC-06", "AccessTests.Access", "{ testiny: abc }")));
        var tests = new[] { new RepositoryTest("Access", "AccessTests", "Access", null, [new TestCaseLink("ACC-06", RepositoryProvider.SystemName)]) };

        RepositoryCases.Validate(CaseFiles.Root, tests, Systems, files).ShouldBe(
        [
            "Access/AccessTests/ACC-06.md: the testiny alias abc is not a Testiny id.",
            "Access/AccessTests/ACC-06.md: Testiny reads the id ACC-06 as its case 6, so a link of it would name both; give the case an id that no other system reads, such as a reference of three parts (SCH-TYP-06).",
        ]);
    }

    [Fact]
    public void Validate_RefusesAFileOutsideTheFolderOfItsTest()
    {
        var files = CaseFiles.Folder(("Schemas/SchemaListTests/SCH-TYP-06.md", CaseFiles.Example));

        RepositoryCases.Validate(CaseFiles.Root, [RestoreType], Systems, files)
            .ShouldBe(["Schemas/SchemaListTests/SCH-TYP-06.md: the case of SchemaRestoreTests.Schema_Restore(type) belongs in Schemas/SchemaRestoreTests/, the folder of its class below Tests/ and the class."]);
    }

    [Fact]
    public void Validate_RefusesATestThatDoesNotExist_OrIsNotNamed()
    {
        var files = CaseFiles.Folder(
            (CaseFiles.ExamplePath, CaseFiles.Example),
            ("Schemas/SchemaListTests/SCH-LST-01.md", "---\nid: SCH-LST-01\ntitle: A case\n---\n\n## Steps\n\n1. Run it.\n"));

        RepositoryCases.Validate(CaseFiles.Root, [], Systems, files).ShouldBe(
        [
            "Schemas/SchemaListTests/SCH-LST-01.md: the front matter names no test (test: <Class>.<Method>, or <Class>.<Method>(<variant>) for a variant of JSON models).",
            "Schemas/SchemaRestoreTests/SCH-TYP-06.md: its test SchemaRestoreTests.Schema_Restore(type) does not exist (test: <Class>.<Method>, or <Class>.<Method>(<variant>) for a variant of JSON models).",
        ]);
    }

    [Fact]
    public void Validate_RefusesATestThatDoesNotLinkItsCase()
    {
        var files = CaseFiles.Folder((CaseFiles.ExamplePath, CaseFiles.Example));
        var test = RestoreType with { Cases = [new TestCaseLink("492", null), new TestCaseLink("491", "Testiny")] };

        RepositoryCases.Validate(CaseFiles.Root, [test], Systems, files)
            .ShouldBe(["Schemas/SchemaRestoreTests/SCH-TYP-06.md: its test SchemaRestoreTests.Schema_Restore(type) does not link the case (it links 492); give it its id SCH-TYP-06 or an alias (491)."]);
    }

    [Fact]
    public void Validate_RefusesALinkOfTheRepositoryWithoutItsFile()
    {
        var files = CaseFiles.Folder();
        var tests = new[]
        {
            new RepositoryTest("Schemas", "SchemaListTests", "Schema_List", null, [new TestCaseLink("SCH-LST-01", null), new TestCaseLink("492", null), new TestCaseLink("JIRA-7", "Jira")]),
        };

        // 492 is a Testiny id, and JIRA-7 is meant for another system.
        RepositoryCases.Validate(CaseFiles.Root, tests, Systems, files)
            .ShouldBe(["SchemaListTests.Schema_List: [TestCase(\"SCH-LST-01\")] links no case file; add Schemas/SchemaListTests/SCH-LST-01.md."]);

        // Without another system, every link meant for the repository needs its file.
        RepositoryCases.Validate(CaseFiles.Root, tests, fileSystem: files).Count.ShouldBe(2);
    }

    [Fact]
    public void Validate_OfAFolderThatDoesNotExist_SaysSo()
    {
        var files = new System.IO.Abstractions.TestingHelpers.MockFileSystem();

        RepositoryCases.Validate(CaseFiles.Root, [], Systems, files).ShouldBe([$"The cases folder {CaseFiles.Root} does not exist."]);
    }

    [Fact]
    public void RepositoryTest_Of_ReadsTheFolderAndTheLinksOfTheMethodAndTheClass()
    {
        var method = typeof(SchemaSampleTests).GetMethod(nameof(SchemaSampleTests.Schema_Restore))!;

        var test = RepositoryTest.Of(typeof(SchemaSampleTests), method, SchemaSampleTests.TestsNamespace);

        test.Folder.ShouldBe("Schemas");
        test.Class.ShouldBe(nameof(SchemaSampleTests));
        test.Name.ShouldBe("SchemaSampleTests.Schema_Restore");
        test.CaseFolder.ShouldBe("Schemas/SchemaSampleTests");
        test.Cases.ShouldBe([new TestCaseLink("491", null), new TestCaseLink("SCH-TYP-06", RepositoryProvider.SystemName), new TestCaseLink("SCH-ALL-01", null)], ignoreOrder: true);

        var variant = RepositoryTest.Of(typeof(SchemaSampleTests), method, "Other.Namespace", "type", [new TestCaseLink("491", null)]);
        variant.Folder.ShouldBeEmpty();
        variant.Name.ShouldBe("SchemaSampleTests.Schema_Restore(type)");
        variant.CaseFolder.ShouldBe("SchemaSampleTests");
        variant.Cases.ShouldHaveSingleItem().Id.ShouldBe("491");
    }
}

namespace _42.Testing.UI.Automation.Reporting.Repository.UnitTests;

public sealed class RepositoryCaseCatalogTests
{
    [Fact]
    public void Load_ReadsEveryCaseFileBelowTheFolder_ButItsReadme()
    {
        var files = CaseFiles.Folder(
            (CaseFiles.ExamplePath, CaseFiles.Example),
            ("Schemas/SchemaListTests/SCH-LST-01.md", CaseFiles.Case("SCH-LST-01", "SchemaListTests.Schema_List")),
            ("README.md", "# The cases of the suite"),
            ("Schemas/notes.txt", "not a case"));

        var catalog = RepositoryCases.Load(CaseFiles.Root, files);

        catalog.Exists.ShouldBeTrue();
        catalog.Root.ShouldBe(CaseFiles.Root);
        catalog.Files.Select(file => file.Path).ShouldBe(["Schemas/SchemaListTests/SCH-LST-01.md", CaseFiles.ExamplePath]);
        catalog.Cases.Select(testCase => testCase.Id).ShouldBe(["SCH-LST-01", "SCH-TYP-06"]);
        catalog.Problems.ShouldBeEmpty();
    }

    [Fact]
    public void Load_OfAFolderThatDoesNotExist_IsEmpty()
    {
        var catalog = RepositoryCases.Load(CaseFiles.Root, new System.IO.Abstractions.TestingHelpers.MockFileSystem());

        catalog.Exists.ShouldBeFalse();
        catalog.Files.ShouldBeEmpty();
        catalog.Find("SCH-TYP-06").ShouldBeNull();
    }

    [Theory]
    [InlineData("SCH-TYP-06")]
    [InlineData("sch-typ-06")]
    [InlineData(" 491 ")]
    public void Find_ResolvesTheIdAndTheAliases(string id)
    {
        var catalog = RepositoryCases.Load(CaseFiles.Root, CaseFiles.Folder((CaseFiles.ExamplePath, CaseFiles.Example)));

        catalog.Find(id).ShouldNotBeNull().Id.ShouldBe("SCH-TYP-06");
    }

    [Fact]
    public void Find_PrefersAnIdOverAnAlias()
    {
        var catalog = RepositoryCases.Load(CaseFiles.Root, CaseFiles.Folder(
            ("A/ATests/CASE-A.md", CaseFiles.Case("CASE-A", "ATests.A", "{ other: CASE-B }")),
            ("B/BTests/CASE-B.md", CaseFiles.Case("CASE-B", "BTests.B"))));

        catalog.Find("CASE-B").ShouldNotBeNull().Id.ShouldBe("CASE-B");
        catalog.FindById("491").ShouldBeNull();
        catalog.Find("unknown").ShouldBeNull();
    }

    [Fact]
    public void FindBroken_FindsAFileWhoseFrontMatterDoesNotParse_ByItsName()
    {
        var catalog = RepositoryCases.Load(CaseFiles.Root, CaseFiles.Folder(("A/ATests/CASE-A.md", "no front matter")));

        catalog.Cases.ShouldBeEmpty();
        catalog.Find("CASE-A").ShouldBeNull();
        catalog.FindBroken("case-a").ShouldNotBeNull().Path.ShouldBe("A/ATests/CASE-A.md");
        catalog.Problems.ShouldHaveSingleItem().ToString().ShouldStartWith("A/ATests/CASE-A.md, line 1: the front matter is required");
    }
}

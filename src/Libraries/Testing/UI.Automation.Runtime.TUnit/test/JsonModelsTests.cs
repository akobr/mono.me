using _42.Testing.UI.Automation.Runtime.Scenarios;
using _42.Testing.UI.Automation.Runtime.TUnit.UnitTests.Fixtures;

namespace _42.Testing.UI.Automation.Runtime.TUnit.UnitTests;

public sealed class JsonModelsTests
{
    [Fact]
    public void Read_GivesARowPerVariant_WithItsDisplayNameCategoriesAndSkip()
    {
        var rows = JsonModels.Read<KindModel>(typeof(VariantTests), nameof(VariantTests.Restore));

        rows.Select(row => row.DisplayName).ShouldBe(["Restore(type)", "Restore(annotation)", "Restore(descendant)"]);
        rows.Select(row => row.Data).ShouldBe([new KindModel(FixtureKind.Type), new KindModel(FixtureKind.Annotation), new KindModel(FixtureKind.Descendant)]);
        rows[0].Categories.ShouldBeNull();
        rows[1].Categories.ShouldBe(["Smoke", "Nightly"]);
        rows[0].Skip.ShouldBeNull();
        rows[2].Skip.ShouldBe("Not yet.");
        VariantTests.Kinds().Select(row => row.DisplayName).ShouldBe(rows.Select(row => row.DisplayName));
    }

    [Fact]
    public void Read_RefusesKeysWithoutAPublicTestMethod_AndATestWithoutAKey()
    {
        var problems = ProblemsOf<TroubledTests>(nameof(TroubledTests.Other));

        problems.ShouldBe(
        [
            $"TroubledTests.json: Helper is not a public [Test] method of {typeof(TroubledTests).FullName}.",
            $"TroubledTests.json: Missing is not a public [Test] method of {typeof(TroubledTests).FullName}.",
            "TroubledTests.json: the file has no key Other; its variants go in \"Other\": [ { \"$name\": \"…\", … } ], or with shared keys in \"Other\": { \"$shared\": { … }, \"$variants\": [ … ] }.",
        ]);
    }

    [Fact]
    public void Read_RefusesADisplayName_OnTheMethod_OrOnTheClass()
    {
        ProblemsOf<TroubledTests>(nameof(TroubledTests.Restore))
            .ShouldContain("TroubledTests.json: Restore: [DisplayName] on the method replaces the names of its variants; a test with JSON models is named by their $name.");
        ProblemsOf<NamedClassTests>(nameof(NamedClassTests.Restore)).ShouldHaveSingleItem()
            .ShouldBe("NamedClassTests.json: Restore: [DisplayName] on the class NamedClassTests replaces the names of its variants; a test with JSON models is named by their $name.");
    }

    [Fact]
    public void Read_NamesTheExpectedResource_TheNearMatch_AndTheProjectItem_WhenTheFileIsMissing()
    {
        var problem = ProblemsOf<MisplacedTests>(nameof(MisplacedTests.Restore)).ShouldHaveSingleItem();

        problem.ShouldStartWith(
            "MisplacedTests.json: the assembly 42.Testing.UI.Automation.Runtime.TUnit.UnitTests has no resource "
            + "_42.Testing.UI.Automation.Runtime.TUnit.UnitTests.Fixtures.MisplacedTests.json, the JSON models of "
            + "_42.Testing.UI.Automation.Runtime.TUnit.UnitTests.Fixtures.MisplacedTests. It has "
            + "_42.Testing.UI.Automation.Runtime.TUnit.UnitTests.Fixtures.Elsewhere.MisplacedTests.json, whose name does not follow the namespace of the class.");
        problem.ShouldContain("<EmbeddedResource Include=\"Tests\\**\\*.json\" />");
        problem.ShouldContain("without DependentUpon");
    }

    [Fact]
    public void Read_NamesTheExpectedResource_WithoutANearMatch()
    {
        var problem = ProblemsOf<JsonModelsTests>("Read_NamesTheExpectedResource_WithoutANearMatch").ShouldHaveSingleItem();

        problem.ShouldStartWith($"JsonModelsTests.json: the assembly 42.Testing.UI.Automation.Runtime.TUnit.UnitTests has no resource {typeof(JsonModelsTests).FullName}.json, the JSON models of {typeof(JsonModelsTests).FullName}. Put JsonModelsTests.json next to");
        problem.ShouldNotContain("It has");
    }

    [Fact]
    public void Read_GivesEveryProblemAtOnce()
    {
        var exception = Should.Throw<ScenarioModelException>(() => JsonModels.Read<KindModel>(typeof(TroubledTests), nameof(TroubledTests.Restore)));

        exception.Problems.Count.ShouldBe(5);
        exception.Problems[0].ShouldStartWith("TroubledTests.json: Restore: [DisplayName] on the method");
        exception.Problems[1].ShouldStartWith("TroubledTests.json: Helper is not a public [Test] method");
        exception.Problems[2].ShouldStartWith("TroubledTests.json: Missing is not a public [Test] method");
        exception.Problems[3].ShouldStartWith("TroubledTests.json: Restore[1] (bad): $.kind: The JSON value could not be converted to ");
        exception.Problems[4].ShouldStartWith("TroubledTests.json: Restore[2] (worse): $.colour: The JSON property 'colour' could not be mapped");
        exception.Message.ShouldStartWith($"5 problems in the JSON models:{Environment.NewLine}- TroubledTests.json: Restore: [DisplayName]");
    }

    [Fact]
    public void Read_GivesTheProblemsOfAFileThatDoesNotParse()
    {
        ProblemsOf<BrokenTests>(nameof(BrokenTests.Restore)).ShouldHaveSingleItem().ShouldBe("BrokenTests.json: Restore[1]: $name is missing.");
    }

    [Fact]
    public void IsTest_IsAPublicMethodWithTest()
    {
        JsonModels.IsTest(typeof(TroubledTests), nameof(TroubledTests.Restore)).ShouldBeTrue();
        JsonModels.IsTest(typeof(TroubledTests), "Helper").ShouldBeFalse();
        JsonModels.IsTest(typeof(TroubledTests), "Missing").ShouldBeFalse();
    }

    private static IReadOnlyList<string> ProblemsOf<TClass>(string method)
    {
        return Should.Throw<ScenarioModelException>(() => JsonModels.Read<KindModel>(typeof(TClass), method)).Problems;
    }
}

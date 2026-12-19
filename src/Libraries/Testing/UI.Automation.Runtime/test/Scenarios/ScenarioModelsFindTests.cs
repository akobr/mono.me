using _42.Testing.UI.Automation.Runtime.Scenarios;
using _42.Testing.UI.Automation.Runtime.UnitTests.Scenarios.Fixtures;

namespace _42.Testing.UI.Automation.Runtime.UnitTests.Scenarios;

public sealed class ScenarioModelsFindTests
{
    [Fact]
    public void ResourceNameOf_IsTheFullNameOfTheClass_AndJson()
    {
        ScenarioModels.ResourceNameOf(typeof(ModelledTests)).ShouldBe("_42.Testing.UI.Automation.Runtime.UnitTests.Scenarios.Fixtures.ModelledTests.json");
        typeof(ModelledTests).Assembly.GetManifestResourceNames().ShouldContain(ScenarioModels.ResourceNameOf(typeof(ModelledTests)));
    }

    [Fact]
    public void Find_ReadsTheEmbeddedModels_OfTheClass_Once()
    {
        var file = ScenarioModels.Find(typeof(ModelledTests)).ShouldNotBeNull();

        file.Source.ShouldBe("ModelledTests.json");
        file.Methods.ShouldBe([nameof(ModelledTests.Restore)]);
        file.VariantsOf(nameof(ModelledTests.Restore)).Select(variant => variant.DisplayName).ShouldBe(["Restore(type)", "Restore(annotation)"]);
        file.VariantsOf(nameof(ModelledTests.Restore))[1].Case.ShouldBe(new TestCaseLink("489", null));
        file.VariantsOf(nameof(ModelledTests.Restore))[1].Bind<SampleModel>().ShouldBe(new SampleModel(SampleKind.Annotation, "Annotation", 2));
        ScenarioModels.Find(typeof(ModelledTests)).ShouldBeSameAs(file);
    }

    [Fact]
    public void Find_IsNull_WithoutTheResource()
    {
        ScenarioModels.Find(typeof(UnmodelledTests)).ShouldBeNull();
        ScenarioModels.Find(typeof(ScenarioModelsFindTests)).ShouldBeNull();
    }

    [Fact]
    public void Find_GivesTheSameException_ForABrokenFile_EveryTime()
    {
        var first = Should.Throw<ScenarioModelException>(() => ScenarioModels.Find(typeof(BrokenModelsTests)));
        var second = Should.Throw<ScenarioModelException>(() => ScenarioModels.Find(typeof(BrokenModelsTests)));

        second.ShouldBeSameAs(first);
        first.Problems.ShouldBe(
        [
            "BrokenModelsTests.json: Restore[0]: $name is missing.",
            "BrokenModelsTests.json: Restore[1] (Annotation): $name must be lowercase words joined by hyphens (^[a-z0-9]+(-[a-z0-9]+)*$), not \"Annotation\".",
        ]);
    }
}

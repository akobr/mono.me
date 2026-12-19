using _42.Testing.UI.Automation.Runtime.Scenarios;

namespace _42.Testing.UI.Automation.Runtime.UnitTests.Scenarios;

public sealed class ScenarioVariantBindTests
{
    [Fact]
    public void Bind_BindsTheModel_ByCamelCaseNamesInAnyCase_AndEnumNames()
    {
        var variant = VariantOf("""{ "$name": "one", "$case": 491, "kind": "annotation", "Title": "Restore", "COUNT": 2 }""");

        variant.Bind<SampleModel>().ShouldBe(new SampleModel(SampleKind.Annotation, "Restore", 2));
        variant.Bind(typeof(SampleModel)).ShouldBe(new SampleModel(SampleKind.Annotation, "Restore", 2));
        VariantOf("""{ "$name": "one", "kind": "Descendant", "title": "Restore", "count": 0, "note": null }""").Bind<SampleModel>()
            .ShouldBe(new SampleModel(SampleKind.Descendant, "Restore", 0));
    }

    [Fact]
    public void Bind_RefusesAnUnknownProperty()
    {
        ProblemOf("""{ "$name": "one", "kind": "type", "title": "Restore", "count": 1, "colour": "red" }""")
            .ShouldStartWith("Models.json: Restore[0] (one): $.colour: The JSON property 'colour' could not be mapped to any .NET member");
    }

    [Fact]
    public void Bind_RefusesAMissingRequiredParameter()
    {
        ProblemOf("""{ "$name": "one", "kind": "type", "title": "Restore" }""")
            .ShouldBe($"Models.json: Restore[0] (one): $: JSON deserialization for type '{typeof(SampleModel).FullName}' was missing required properties including: 'count'.");
    }

    [Fact]
    public void Bind_RefusesNullForANonNullableProperty()
    {
        ProblemOf("""{ "$name": "one", "kind": "type", "title": null, "count": 1 }""")
            .ShouldStartWith("Models.json: Restore[0] (one): $.title: ");
    }

    [Theory]
    [InlineData("1")]
    [InlineData("\"1\"")]
    [InlineData("\"restore\"")]
    public void Bind_RefusesAnEnumThatIsNoName(string kind)
    {
        ProblemOf($$"""{ "$name": "one", "kind": {{kind}}, "title": "Restore", "count": 1 }""")
            .ShouldStartWith("Models.json: Restore[0] (one): $.kind: The JSON value could not be converted to ");
    }

    [Fact]
    public void Bind_RefusesANumberAsAString()
    {
        ProblemOf("""{ "$name": "one", "kind": "type", "title": "Restore", "count": "1" }""")
            .ShouldStartWith("Models.json: Restore[0] (one): $.count: The JSON value could not be converted to ");
    }

    // The names match in any case, so "Kind" and "kind" are one property written twice.
    [Fact]
    public void Bind_RefusesANameTwice_AlsoInAnotherCase()
    {
        ProblemOf("""{ "$name": "one", "Kind": "type", "kind": "annotation", "title": "Restore", "count": 1 }""")
            .ShouldStartWith("Models.json: Restore[0] (one): $.kind: ");
        ProblemOf("""{ "$name": "one", "kind": "type", "title": "Restore", "count": 1, "COUNT": 2 }""")
            .ShouldStartWith("Models.json: Restore[0] (one): $.COUNT: ");
    }

    // A type System.Text.Json cannot bind at all (here a constructor parameter that binds to no property) is a problem of
    // the variant too, so that a reader collects it with the others.
    [Fact]
    public void Bind_RefusesAModelTypeThatCannotBeBound()
    {
        var exception = Should.Throw<ScenarioModelException>(() => VariantOf("""{ "$name": "one", "kind": "type" }""").Bind<UnboundModel>());

        exception.Problems.ShouldHaveSingleItem().ShouldStartWith("Models.json: Restore[0] (one): UnboundModel cannot be bound: ");
        exception.InnerException.ShouldBeOfType<InvalidOperationException>();
    }

    // The model's own constructor may refuse a value; its exception is a problem of the variant, on one line.
    [Fact]
    public void Bind_NamesTheVariant_WhenTheModelsConstructorRefusesIt()
    {
        var exception = Should.Throw<ScenarioModelException>(() => VariantOf("""{ "$name": "one", "count": -1 }""").Bind<CheckedModel>());

        var problem = exception.Problems.ShouldHaveSingleItem();
        problem.ShouldStartWith("Models.json: Restore[0] (one): CheckedModel refused the model: ArgumentOutOfRangeException: count ");
        problem.ShouldNotContain('\n');
        exception.InnerException.ShouldBeOfType<ArgumentOutOfRangeException>();
        VariantOf("""{ "$name": "one", "count": 1 }""").Bind<CheckedModel>().ShouldBe(new CheckedModel(1));
    }

    [Fact]
    public void Bind_LeavesOutTheLineNumbers_WhichCountInTheModel()
    {
        var problems = new[]
        {
            ProblemOf("""{ "$name": "one", "kind": "nope", "title": "Restore", "count": 1 }"""),
            ProblemOf("""{ "$name": "one", "kind": "type", "title": "Restore", "count": 1, "colour": "red" }"""),
            ProblemOf("""{ "$name": "one", "kind": "type", "title": "Restore", "count": 1.5 }"""),
        };

        problems.ShouldAllBe(problem => !problem.Contains("LineNumber") && !problem.Contains("BytePositionInLine") && !problem.Contains(" Path: ") && problem.EndsWith('.'));
    }

    private static ScenarioVariant VariantOf(string variant)
    {
        return ScenarioModels.Parse($$"""{ "Restore": [{{variant}}] }""", "Models.json").VariantsOf("Restore")[0];
    }

    private static string ProblemOf(string variant)
    {
        var exception = Should.Throw<ScenarioModelException>(() => VariantOf(variant).Bind<SampleModel>());
        exception.InnerException.ShouldNotBeNull();
        return exception.Problems.ShouldHaveSingleItem();
    }
}

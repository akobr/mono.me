using _42.Testing.UI.Automation.Runtime.Scenarios;

namespace _42.Testing.UI.Automation.Runtime.UnitTests.Scenarios;

public sealed class ScenarioModelsParseTests
{
    private const string Valid = """
        {
          // The first method.
          "Restore": [
            { "$name": "type", "$case": 491, "kind": "type" },
            {
              "$name": "annotation",
              "$case": "TC-489",
              "$labels": ["Smoke", "nightly"],
              "kind": "annotation",
              "options": { "force": true, },
            },
            /* Skipped for now. */ { "$name": "descendant", "$skip": "Not yet.", "kind": "descendant" },
          ],
          "History": [
            { "$name": "only" },
          ],
        }
        """;

    [Fact]
    public void Parse_ReadsTheMethodsInOrder_AndEveryDescriptor()
    {
        var file = ScenarioModels.Parse(Valid, "Models.json");

        file.Source.ShouldBe("Models.json");
        file.Methods.ShouldBe(["Restore", "History"]);
        file.VariantsOf("Missing").ShouldBeEmpty();

        var restore = file.VariantsOf("Restore");
        restore.Select(variant => variant.Name).ShouldBe(["type", "annotation", "descendant"]);
        restore.Select(variant => variant.Index).ShouldBe([0, 1, 2]);
        restore.Select(variant => variant.DisplayName).ShouldBe(["Restore(type)", "Restore(annotation)", "Restore(descendant)"]);
        restore.ShouldAllBe(variant => variant.Source == "Models.json" && variant.Method == "Restore");

        restore[0].Case.ShouldBe(new TestCaseLink("491", null));
        restore[0].Labels.ShouldBeEmpty();
        restore[0].Skip.ShouldBeNull();
        restore[1].Case.ShouldBe(new TestCaseLink("TC-489", null));
        restore[1].Labels.ShouldBe(["Smoke", "nightly"]);
        restore[2].Case.ShouldBeNull();
        restore[2].Skip.ShouldBe("Not yet.");
    }

    [Fact]
    public void Parse_GivesTheModel_WithoutItsDescriptors()
    {
        var file = ScenarioModels.Parse(Valid, "Models.json");

        file.VariantsOf("Restore")[0].Model.GetRawText().ShouldBe("""{"kind":"type"}""");
        file.VariantsOf("Restore")[1].Model.GetRawText().ShouldBe("""{"kind":"annotation","options":{"force":true}}""");
        file.VariantsOf("History").ShouldHaveSingleItem().Model.GetRawText().ShouldBe("{}");
    }

    [Theory]
    [InlineData("[]", "Models.json: the root must be an object keyed by the names of test methods, not an array.")]
    [InlineData("\"Restore\"", "Models.json: the root must be an object keyed by the names of test methods, not \"Restore\".")]
    [InlineData("{}", "Models.json: the root object names no test method.")]
    [InlineData("""{ "Restore": {} }""", "Models.json: Restore: $variants is missing.")]
    [InlineData("""{ "Restore": "type" }""", "Models.json: Restore: the value must be an array of variants, or an object with $shared and $variants, not \"type\".")]
    [InlineData("""{ "Restore": [] }""", "Models.json: Restore: the array of variants is empty.")]
    [InlineData("""{ "Restore": [1] }""", "Models.json: Restore[0]: a variant must be an object, not 1.")]
    [InlineData("""{ "Restore": [["type"]] }""", "Models.json: Restore[0]: a variant must be an object, not an array.")]
    public void Parse_RefusesTheShapeOfTheFile(string json, string problem)
    {
        ProblemsOf(json).ShouldHaveSingleItem().ShouldBe(problem);
    }

    [Theory]
    [InlineData("""{ "kind": "type" }""", "Models.json: Restore[0]: $name is missing.")]
    [InlineData("""{ "$name": 1 }""", "Models.json: Restore[0]: $name must be a string, not 1.")]
    [InlineData("""{ "$name": null }""", "Models.json: Restore[0]: $name must be a string, not null.")]
    [InlineData("""{ "$name": "" }""", "Models.json: Restore[0]: $name must be lowercase words joined by hyphens (^[a-z0-9]+(-[a-z0-9]+)*$), not \"\".")]
    [InlineData("""{ "$name": "Type" }""", "Models.json: Restore[0] (Type): $name must be lowercase words joined by hyphens (^[a-z0-9]+(-[a-z0-9]+)*$), not \"Type\".")]
    [InlineData("""{ "$name": "by version" }""", "Models.json: Restore[0] (by version): $name must be lowercase words joined by hyphens (^[a-z0-9]+(-[a-z0-9]+)*$), not \"by version\".")]
    [InlineData("""{ "$name": "by--version" }""", "Models.json: Restore[0] (by--version): $name must be lowercase words joined by hyphens (^[a-z0-9]+(-[a-z0-9]+)*$), not \"by--version\".")]
    [InlineData("""{ "$name": "version-" }""", "Models.json: Restore[0] (version-): $name must be lowercase words joined by hyphens (^[a-z0-9]+(-[a-z0-9]+)*$), not \"version-\".")]
    [InlineData("""{ "$name": "version\n" }""", "Models.json: Restore[0] (version\n): $name must be lowercase words joined by hyphens (^[a-z0-9]+(-[a-z0-9]+)*$), not \"version\\n\".")]
    public void Parse_RefusesAWrongName(string variant, string problem)
    {
        ProblemsOf($$"""{ "Restore": [{{variant}}] }""").ShouldHaveSingleItem().ShouldBe(problem);
    }

    [Fact]
    public void Parse_RefusesANameOfMoreThan40Characters()
    {
        var name = string.Join("-", Enumerable.Repeat("restore", 5)) + "-by";

        name.Length.ShouldBe(42);
        ScenarioModels.Parse($$"""{ "Restore": [{ "$name": "{{new string('a', 40)}}" }] }""", "Models.json").VariantsOf("Restore").ShouldHaveSingleItem().Name.Length.ShouldBe(40);
        ProblemsOf($$"""{ "Restore": [{ "$name": "{{name}}" }] }""").ShouldHaveSingleItem().ShouldBe($"Models.json: Restore[0] ({name}): $name has 42 characters, at most 40.");
    }

    [Fact]
    public void Parse_RefusesANameTwiceInAMethod_ButNotInTwoMethods()
    {
        ProblemsOf("""{ "Restore": [{ "$name": "type" }, { "$name": "annotation" }, { "$name": "type" }] }""")
            .ShouldHaveSingleItem().ShouldBe("Models.json: Restore[2] (type): $name is the name of Restore[0] too; a name is unique in the method.");

        var file = ScenarioModels.Parse("""{ "Restore": [{ "$name": "type" }], "History": [{ "$name": "type" }] }""", "Models.json");
        file.VariantsOf("History").ShouldHaveSingleItem().DisplayName.ShouldBe("History(type)");
    }

    [Theory]
    [InlineData("0", "not 0.")]
    [InlineData("-491", "not -491.")]
    [InlineData("491.5", "not 491.5.")]
    [InlineData("4.91e2", "not 4.91e2.")]
    [InlineData("9223372036854775808", "not 9223372036854775808.")]
    [InlineData("\"\"", "not \"\".")]
    [InlineData("\"  \"", "not \"  \".")]
    [InlineData("true", "not true.")]
    [InlineData("null", "not null.")]
    [InlineData("[491]", "not an array.")]
    public void Parse_RefusesACaseThatIsNoPositiveIntegerOrNonEmptyString(string value, string what)
    {
        ProblemsOf($$"""{ "Restore": [{ "$name": "type", "$case": {{value}} }] }""")
            .ShouldHaveSingleItem().ShouldBe($"Models.json: Restore[0] (type): $case must be a positive integer or a non-empty string, {what}");
    }

    [Theory]
    [InlineData(1L)]
    [InlineData(1234567890123L)]
    [InlineData(long.MaxValue)]
    public void Parse_WritesANumericCaseInInvariantDigits_AsTestCaseAttributeDoes(long id)
    {
        var digits = id.ToString(System.Globalization.CultureInfo.InvariantCulture);
        var variant = ScenarioModels.Parse($$"""{ "Restore": [{ "$name": "type", "$case": {{digits}} }] }""", "Models.json").VariantsOf("Restore")[0];

        variant.Case.ShouldBe(new TestCaseAttribute(id).ToLink());
    }

    [Theory]
    [InlineData("\"Smoke\"", "$labels must be an array of strings, not \"Smoke\".")]
    [InlineData("[1]", "$labels[0] must be a non-empty string, not 1.")]
    [InlineData("[\"Smoke\", \"\"]", "$labels[1] must be a non-empty string, not \"\".")]
    [InlineData("[\"Smoke\", \"smoke\"]", "$labels[1] is \"smoke\", a label of the variant already.")]
    [InlineData("[\"Elementary\"]", "$labels[0] is \"Elementary\", a category of the framework (Elementary, Serial, Maintenance, Area-…) that the method's attributes decide for all its variants.")]
    [InlineData("[\"serial\"]", "$labels[0] is \"serial\", a category of the framework (Elementary, Serial, Maintenance, Area-…) that the method's attributes decide for all its variants.")]
    [InlineData("[\"Maintenance\"]", "$labels[0] is \"Maintenance\", a category of the framework (Elementary, Serial, Maintenance, Area-…) that the method's attributes decide for all its variants.")]
    [InlineData("[\"Area-Schemas\"]", "$labels[0] is \"Area-Schemas\", a category of the framework (Elementary, Serial, Maintenance, Area-…) that the method's attributes decide for all its variants.")]
    public void Parse_RefusesWrongLabels(string value, string what)
    {
        ProblemsOf($$"""{ "Restore": [{ "$name": "type", "$labels": {{value}} }] }""").ShouldHaveSingleItem().ShouldBe($"Models.json: Restore[0] (type): {what}");
    }

    [Fact]
    public void Parse_TakesNoLabels()
    {
        ScenarioModels.Parse("""{ "Restore": [{ "$name": "type", "$labels": [] }] }""", "Models.json").VariantsOf("Restore")[0].Labels.ShouldBeEmpty();
    }

    [Theory]
    [InlineData("\"\"", "not \"\".")]
    [InlineData("\" \"", "not \" \".")]
    [InlineData("true", "not true.")]
    [InlineData("{}", "not an object.")]
    public void Parse_RefusesASkipWithoutAReason(string value, string what)
    {
        ProblemsOf($$"""{ "Restore": [{ "$name": "type", "$skip": {{value}} }] }""").ShouldHaveSingleItem().ShouldBe($"Models.json: Restore[0] (type): $skip must be a non-empty string, the reason, {what}");
    }

    [Fact]
    public void Parse_RefusesAnUnknownDescriptor()
    {
        ProblemsOf("""{ "Restore": [{ "$name": "type", "$skipped": "Not yet.", "kind": "type" }] }""")
            .ShouldHaveSingleItem().ShouldBe("Models.json: Restore[0] (type): $skipped is not a descriptor; the descriptors are $name, $case, $labels and $skip.");
    }

    [Theory]
    [InlineData("""{ "Restore": [{ "$name": "type" }], "Restore": [{ "$name": "other" }] }""", "Models.json: Restore: the key appears more than once.")]
    [InlineData("""{ "Restore": [{ "$name": "type", "$case": 1, "$case": 2 }] }""", "Models.json: Restore[0] (type): $case: the key appears more than once.")]
    [InlineData("""{ "Restore": [{ "$name": "type", "kind": "type", "kind": "annotation", "kind": "descendant" }] }""", "Models.json: Restore[0] (type): $.kind: the key appears more than once.")]
    [InlineData("""{ "Restore": [{ "$name": "type", "options": { "items": [{ "force": true, "force": false }] } }] }""", "Models.json: Restore[0] (type): $.options.items[0].force: the key appears more than once.")]
    [InlineData("""{ "Restore": [{ "$name": "type", "odd key": 1, "odd key": 2 }] }""", "Models.json: Restore[0] (type): $['odd key']: the key appears more than once.")]
    public void Parse_RefusesAKeyTwiceInAnObject(string json, string problem)
    {
        ProblemsOf(json).ShouldHaveSingleItem().ShouldBe(problem);
    }

    [Fact]
    public void Parse_RefusesAFileThatIsNotJson_WithItsPosition()
    {
        var problem = ProblemsOf("""{ "Restore": [ }""").ShouldHaveSingleItem();

        problem.ShouldStartWith("Models.json: not valid JSON: ");
        problem.ShouldContain("LineNumber: 0");
    }

    [Fact]
    public void Parse_CollectsEveryProblem_EachWithTheFileTheMethodTheVariantAndThePath()
    {
        const string json = """
            {
              "Restore": [
                { "kind": "type" },
                { "$name": "Annotation", "$case": 0 },
                { "$name": "descendant", "$labels": ["Elementary"], "$skip": "", "options": { "force": 1, "force": 2 } },
              ],
              "History": {},
            }
            """;

        var exception = Should.Throw<ScenarioModelException>(() => ScenarioModels.Parse(json, "Models.json"));

        exception.Problems.ShouldBe(
        [
            "Models.json: Restore[0]: $name is missing.",
            "Models.json: Restore[1] (Annotation): $name must be lowercase words joined by hyphens (^[a-z0-9]+(-[a-z0-9]+)*$), not \"Annotation\".",
            "Models.json: Restore[1] (Annotation): $case must be a positive integer or a non-empty string, not 0.",
            "Models.json: Restore[2] (descendant): $labels[0] is \"Elementary\", a category of the framework (Elementary, Serial, Maintenance, Area-…) that the method's attributes decide for all its variants.",
            "Models.json: Restore[2] (descendant): $skip must be a non-empty string, the reason, not \"\".",
            "Models.json: Restore[2] (descendant): $.options.force: the key appears more than once.",
            "Models.json: History: $variants is missing.",
        ]);
        exception.Message.ShouldStartWith($"7 problems in the JSON models:{Environment.NewLine}- Models.json: Restore[0]: $name is missing.{Environment.NewLine}");
    }

    [Fact]
    public void Parse_OfTheObjectForm_MergesTheSharedKeys_SharedFirst_AnOverrideInItsPlace()
    {
        const string json = """
            {
              "Restore": {
                "$shared": { "kind": "type", "configuration": { "a": 1 }, "size": 2 },
                "$variants": [
                  { "$name": "type", "$case": 491 },
                  { "$name": "annotation", "extra": true, "configuration": { "b": 2 }, "kind": "annotation" },
                ],
              },
            }
            """;

        var variants = ScenarioModels.Parse(json, "Models.json").VariantsOf("Restore");

        variants.Select(variant => variant.Index).ShouldBe([0, 1]);
        variants[0].Case.ShouldBe(new TestCaseLink("491", null));
        variants[0].Model.GetRawText().ShouldBe("""{"kind":"type","configuration":{"a":1},"size":2}""");
        variants[1].Model.GetRawText().ShouldBe("""{"kind":"annotation","configuration":{"b":2},"size":2,"extra":true}""");
    }

    [Fact]
    public void Parse_OfTheObjectForm_WithoutShared_IsTheArrayForm()
    {
        var file = ScenarioModels.Parse("""{ "Restore": { "$variants": [{ "$name": "type", "kind": "type" }] } }""", "Models.json");

        file.VariantsOf("Restore").ShouldHaveSingleItem().Model.GetRawText().ShouldBe("""{"kind":"type"}""");
    }

    [Theory]
    [InlineData("""{ "$variants": {} }""", "Models.json: Restore: $variants must be an array of variants, not an object.")]
    [InlineData("""{ "$variants": [] }""", "Models.json: Restore: the array of variants is empty.")]
    [InlineData("""{ "$shared": [], "$variants": [{ "$name": "type" }] }""", "Models.json: Restore: $shared must be an object, not an array.")]
    [InlineData("""{ "$shared": { "$case": 1 }, "$variants": [{ "$name": "type" }] }""", "Models.json: Restore: $shared: $case is a descriptor; $shared holds model keys only.")]
    [InlineData("""{ "$shared": {}, "shared": {}, "$variants": [{ "$name": "type" }] }""", "Models.json: Restore: shared is not a key of a method; the keys are $shared and $variants.")]
    [InlineData("""{ "$shared": { "kind": "type" }, "$variants": [{ "$name": "type", "Kind": "type" }] }""", "Models.json: Restore[0] (type): Kind and the shared key kind differ only in case.")]
    [InlineData("""{ "$shared": { "a": { "b": 1, "b": 2 } }, "$variants": [{ "$name": "type" }, { "$name": "other" }] }""", "Models.json: Restore: $shared.a.b: the key appears more than once.")]
    [InlineData("""{ "$shared": { "a": 1, "a": 2 }, "$variants": [{ "$name": "type" }, { "$name": "other" }] }""", "Models.json: Restore: $shared.a: the key appears more than once.")]
    [InlineData("""{ "$variants": [{ "$name": "type" }], "$variants": [{ "$name": "other" }] }""", "Models.json: Restore: $variants: the key appears more than once.")]
    public void Parse_OfTheObjectForm_RefusesItsShape(string method, string problem)
    {
        ProblemsOf($$"""{ "Restore": {{method}} }""").ShouldHaveSingleItem().ShouldBe(problem);
    }

    [Fact]
    public void Parse_OfTheObjectForm_GivesTheIndexInVariants_InItsProblems()
    {
        ProblemsOf("""{ "Restore": { "$shared": { "kind": "type" }, "$variants": [{ "$name": "type" }, { "kind": "unit" }] } }""")
            .ShouldHaveSingleItem()
            .ShouldBe("Models.json: Restore[1]: $name is missing.");
    }

    [Fact]
    public void ScenarioModelException_OfOneProblem_IsThatProblem()
    {
        new ScenarioModelException(["Models.json: Restore[0]: $name is missing."]).Message.ShouldBe("Models.json: Restore[0]: $name is missing.");
        Should.Throw<ArgumentException>(() => new ScenarioModelException([]));
    }

    private static IReadOnlyList<string> ProblemsOf(string json)
    {
        return Should.Throw<ScenarioModelException>(() => ScenarioModels.Parse(json, "Models.json")).Problems;
    }
}

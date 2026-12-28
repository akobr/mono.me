using System.Text.Json;
using System.Text.Json.Nodes;
using _42.Testing.UI.Automation.Runtime.Models;
using _42.Testing.UI.Automation.Runtime.UnitTests.Fakes;

namespace _42.Testing.UI.Automation.Runtime.UnitTests.Models;

// input.json and output.json as files: written with the relaxed encoder and every string redacted, read back by schema.
public sealed class ModelFilesTests
{
    [Fact]
    public void OutputModel_IsReadBack_AsItWasWritten_IgnoringWhatItDoesNotKnow()
    {
        var file = new OutputModelFile(
            ModelTest.Of(TestData.Identity("Bulk", new TestCaseLink("2", "Testiny"))),
            2,
            OutputModelFile.PhoneLayout,
            TestOutcome.Failed,
            [new OutputStep(1, 3, "Open <org>", new JsonObject { ["page"] = new JsonObject { ["kind"] = "url", ["url"] = "/orgs/<org>" } })]);
        var json = file.Write();
        var extended = JsonNode.Parse(json)!.AsObject();
        extended["later"] = "a field of a newer writer";

        var read = OutputModelFile.Read(extended.ToJsonString());

        json.ShouldStartWith("{\n  \"schema\": \"42.ui-automation.output.v1\",".ReplaceLineEndings());
        json.ShouldContain("\"title\": \"Open <org>\"");
        json.ShouldContain("\"outcome\": \"Failed\"");
        read.Test.ShouldBe(file.Test with { Cases = read.Test.Cases });
        read.Test.Cases.ShouldBe(file.Test.Cases);
        (read.Attempt, read.Layout, read.Outcome).ShouldBe((2, OutputModelFile.PhoneLayout, TestOutcome.Failed));
        var step = read.Steps.ShouldHaveSingleItem();
        (step.Index, step.CaseStep, step.Title).ShouldBe((1, (int?)3, "Open <org>"));
        step.Observations["page"]!["url"]!.GetValue<string>().ShouldBe("/orgs/<org>");
    }

    // A command that ran for rst.a and then for rst.A, and an answer with "id" and "ID", are two values each.
    [Fact]
    public void OutputModel_KeepsNames_ThatDifferOnlyInTheirCase()
    {
        var value = new JsonObject { ["kind"] = "value", ["value"] = new JsonObject { ["id"] = 1, ["ID"] = 2 } };
        var step = new OutputStep(1, 1, "Read", new JsonObject { ["sform story get rst.a"] = value, ["sform story get rst.A"] = value.DeepClone() });
        var file = new OutputModelFile(ModelTest.Of(TestData.Identity("Read")), 1, null, TestOutcome.Passed, [step]);

        var read = OutputModelFile.Read(file.Write()).Steps.ShouldHaveSingleItem().Observations;

        read.Select(pair => pair.Key).ShouldBe(["sform story get rst.a", "sform story get rst.A"]);
        read["sform story get rst.A"]!["value"]!.ToJsonString().ShouldBe("""{"id":1,"ID":2}""");
    }

    [Theory]
    [InlineData("""{ "schema": "42.ui-automation.input.v1" }""", "output.json has the schema 42.ui-automation.input.v1, not 42.ui-automation.output.v1.")]
    [InlineData("""{ "steps": [] }""", "output.json has the schema (none), not 42.ui-automation.output.v1.")]
    [InlineData("""[ 1 ]""", "output.json must hold a JSON object.")]
    [InlineData("""{ "schema": """, "output.json is not valid JSON: ")]
    [InlineData("""{ "schema": "42.ui-automation.output.v1", "attempt": "first" }""", "output.json is no output model: ")]
    [InlineData("""{ "schema": "42.ui-automation.output.v1", "attempt": 1, "attempt": 2 }""", "output.json cannot be read: ")]
    [InlineData("""{ "schema": "42.ui-automation.output.v1", "outcome": "\ud83d" }""", "output.json is no output model: ")]
    public void OutputModel_RefusesAFileOfAnotherSchema_OrNoModel(string json, string expected)
    {
        Should.Throw<InvalidDataException>(() => OutputModelFile.Read(json)).Message.ShouldStartWith(expected);
    }

    [Theory]
    [InlineData("""{ "steps": [] }""", "output.json holds no test.")]
    [InlineData("""{ "test": null, "steps": [] }""", "output.json holds no test.")]
    [InlineData("""{ "test": { "class": "Sample.Tests.SampleTests", "method": "Bulk", "displayName": "Bulk", "cases": [] }, "steps": [] }""", "output.json has a test without its id, class, method, display name or cases.")]
    [InlineData("""{ "test": { "id": "a/b/Bulk", "class": "Sample.Tests.SampleTests", "method": "Bulk", "displayName": "Bulk" }, "steps": [] }""", "output.json has a test without its id, class, method, display name or cases.")]
    [InlineData("""{ "test": { "id": "a/b/Bulk", "class": "Sample.Tests.SampleTests", "method": "Bulk", "displayName": "Bulk", "cases": [{ "system": "Testiny" }] }, "steps": [] }""", "output.json has a case of the test without its id.")]
    [InlineData("""{ "test": { "id": "a/b/Bulk", "class": "Sample.Tests.SampleTests", "method": "Bulk", "displayName": "Bulk", "cases": [null] }, "steps": [] }""", "output.json has a case of the test without its id.")]
    [InlineData("""{ "test": { "id": "a/b/Bulk", "class": "Sample.Tests.SampleTests", "method": "Bulk", "displayName": "Bulk", "cases": [] } }""", "output.json holds no steps.")]
    [InlineData("""{ "test": { "id": "a/b/Bulk", "class": "Sample.Tests.SampleTests", "method": "Bulk", "displayName": "Bulk", "cases": [] }, "steps": [null] }""", "output.json has a step without its title or observations.")]
    [InlineData("""{ "test": { "id": "a/b/Bulk", "class": "Sample.Tests.SampleTests", "method": "Bulk", "displayName": "Bulk", "cases": [] }, "steps": [{ "index": 1, "observations": {} }] }""", "output.json has a step without its title or observations.")]
    [InlineData("""{ "test": { "id": "a/b/Bulk", "class": "Sample.Tests.SampleTests", "method": "Bulk", "displayName": "Bulk", "cases": [] }, "steps": [{ "index": 1, "title": "Run" }] }""", "output.json has a step without its title or observations.")]
    public void OutputModel_RefusesAFileWithoutWhatAReaderNeeds(string members, string expected)
    {
        var json = JsonNode.Parse(members)!.AsObject();
        json.Insert(0, "schema", OutputModelFile.SchemaName);

        Should.Throw<InvalidDataException>(() => OutputModelFile.Read(json.ToJsonString())).Message.ShouldBe(expected);
    }

    [Fact]
    public void InputModel_IsWrittenRedacted_WithTheNamesOfTheTargetAfterTheFieldsOfTheRun()
    {
        using var value = JsonDocument.Parse("""{ "token": "tok-123456", "tok-123456": true }""");
        var file = new InputModelFile(
            ModelTest.Of(TestData.Identity("Bulk")),
            1,
            new InputModelFile.DeclaredModel("Sample.Tests.SampleTests.json", "Bulk", "two-words", "sha256:ab", value.RootElement.Clone()),
            new Dictionary<string, string> { ["<run>"] = "20261031-142500-abcd", ["<org>"] = "acme & co" },
            new InputModelFile.RunFacts("20261031-142500-abcd", 7, 11, null, "https://admin.example.test", "u-1234abcd") { Names = { ["org"] = "acme & co" } });

        var json = file.Write(text => (text ?? string.Empty).Replace("tok-123456", "***", StringComparison.Ordinal));

        var root = JsonNode.Parse(json)!.AsObject();
        root.Select(pair => pair.Key).ShouldBe(["schema", "test", "attempt", "model", "placeholders", "run"]);
        root["model"]!["value"]!.ToJsonString().ShouldBe("""{"token":"***","***":true}""");
        root["run"]!.AsObject().Select(pair => pair.Key).ShouldBe(["runId", "seed", "testSeed", "profile", "target", "user", "org"]);
        json.ShouldContain("\"<org>\": \"acme & co\"");
        json.ShouldNotContain("tok-123456");
    }

    [Fact]
    public void InputModel_IsReadBack_AsItWasWritten_IgnoringWhatItDoesNotKnow()
    {
        var file = new InputModelFile(
            ModelTest.Of(TestData.Identity("Bulk")),
            2,
            null,
            new Dictionary<string, string> { ["<run>"] = "20261031-142500-abcd", ["<organization>"] = "acme" },
            new InputModelFile.RunFacts("20261031-142500-abcd", 7, 11, null, "https://admin.example.test", null) { Names = { ["organization"] = "acme" } });
        var extended = JsonNode.Parse(file.Write())!.AsObject();
        extended["later"] = "a field of a newer writer";

        var read = InputModelFile.Read(extended.ToJsonString());

        (read.Test.Method, read.Attempt, read.Model).ShouldBe(("Bulk", 2, null));
        read.Placeholders.ShouldBe(file.Placeholders);
        (read.Run.RunId, read.Run.Target).ShouldBe(("20261031-142500-abcd", "https://admin.example.test"));
        read.Run.Names["organization"].ShouldBeOfType<JsonElement>().GetString().ShouldBe("acme");
    }

    [Theory]
    [InlineData("""{ "schema": "42.ui-automation.output.v1" }""", "input.json has the schema 42.ui-automation.output.v1, not 42.ui-automation.input.v1.")]
    [InlineData("""{ "schema": """, "input.json is not valid JSON: ")]
    [InlineData("""{ "schema": "42.ui-automation.input.v1", "attempt": "first" }""", "input.json is no input model: ")]
    [InlineData("""{ "schema": "42.ui-automation.input.v1", "attempt": 1, "attempt": 2 }""", "input.json cannot be read: ")]
    [InlineData("""{ "schema": "42.ui-automation.input.v1", "test": {}, "placeholders": { "<rst>": "\ud83d" }, "run": {} }""", "input.json is no input model: ")]
    [InlineData("""{ "schema": "42.ui-automation.input.v1", "placeholders": {}, "run": {} }""", "input.json holds no test.")]
    [InlineData("""{ "schema": "42.ui-automation.input.v1", "test": {}, "run": {} }""", "input.json holds no placeholders.")]
    [InlineData("""{ "schema": "42.ui-automation.input.v1", "test": {}, "placeholders": { "<rst>": null }, "run": {} }""", "input.json holds a placeholder without a value.")]
    [InlineData("""{ "schema": "42.ui-automation.input.v1", "test": {}, "placeholders": {} }""", "input.json holds no run.")]
    public void InputModel_RefusesAFileOfAnotherSchema_OrWithoutWhatAReaderNeeds(string json, string expected)
    {
        Should.Throw<InvalidDataException>(() => InputModelFile.Read(json)).Message.ShouldStartWith(expected);
    }
}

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

    [Theory]
    [InlineData("""{ "schema": "42.ui-automation.input.v1" }""", "output.json has the schema 42.ui-automation.input.v1, not 42.ui-automation.output.v1.")]
    [InlineData("""{ "steps": [] }""", "output.json has the schema (none), not 42.ui-automation.output.v1.")]
    [InlineData("""[ 1 ]""", "output.json must hold a JSON object.")]
    [InlineData("""{ "schema": """, "output.json is not valid JSON: ")]
    [InlineData("""{ "schema": "42.ui-automation.output.v1", "attempt": "first" }""", "output.json is no output model: ")]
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
}

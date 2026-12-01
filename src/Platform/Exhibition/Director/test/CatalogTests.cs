using System.Text.Json;
using System.Text.Json.Nodes;

using _42.Platform.Exhibition.Director.Catalog;
using _42.Platform.Exhibition.Director.UnitTests.Support;

namespace _42.Platform.Exhibition.Director.UnitTests;

// The catalog is data, and the Director checks all of it before it takes a request: a scenario that is wrong would be
// played on the stage that everyone shares. Each test here breaks one rule in a copy of the embedded files.
public class CatalogTests
{
    private const string Kaboom = "kaboom.json";
    private const string NineLives = "nine-lives.json";
    private const string SlowSkates = "slow-skates.json";
    private const string WestCoast = "west-coast.json";

    [Fact]
    public void TheEmbeddedCatalog_IsTheTenScenariosInTheirOrder_AndTheBaseline()
    {
        var catalog = TestCatalog.Embedded;

        catalog.Scenarios.Select(scenario => scenario.Id).ShouldBe(
            ["kaboom", "slow-skates", "contract-over", "hang-time", "gravity-on", "nine-lives", "more-leave", "west-coast", "gif-freeze", "rebrand-acme"]);

        catalog.Baseline.Select(write => (write.Kind, write.Key)).ShouldBe(
            [(WriteKind.AnnotationPatch, "exe.acme.crm.rocket-skates"), (WriteKind.AnnotationPatch, "exe.globex.social.doomsday-ux")]);
        catalog.Baseline.ShouldAllBe(write => write.Apply.GetProperty("ExpiresAt").ValueKind == JsonValueKind.Null);

        catalog.Find("kaboom")!.HoldSeconds.ShouldBe(60);
        catalog.Find("no-such-scenario").ShouldBeNull();

        // the files of the assembly: the scenarios and the two special ones, and not the README of the folder
        TestCatalog.Files().Select(file => file.Name).ShouldBe(
            [
                "_baseline.json", "_order.json", "contract-over.json", "gif-freeze.json", "gravity-on.json", "hang-time.json",
                "kaboom.json", "more-leave.json", "nine-lives.json", "rebrand-acme.json", "slow-skates.json", "west-coast.json",
            ],
            ignoreOrder: true);
    }

    [Fact]
    public void ARefusedStep_HasNoRestore_AndAnAcceptedOneHasBothValues()
    {
        var nineLives = TestCatalog.Embedded.Find("nine-lives")!;

        nineLives.Steps[0].Outcome.ShouldBe(StepOutcome.Refused);
        nineLives.Steps[0].Write.Restore.ShouldBeNull();
        nineLives.Steps[1].Outcome.ShouldBe(StepOutcome.Accepted);
        nineLives.Steps[1].Write.Restore!.Value.GetRawText().ShouldContain("9");
    }

    [Fact]
    public void TheId_IsTheFileName()
    {
        ShouldBreak(Kaboom, root => root["id"] = "kaboom-2", "id: must be the file name, 'kaboom'");
        ShouldBreak([.. TestCatalog.Without(Kaboom), new ScenarioFile("Kaboom.json", Text(Kaboom))], "Kaboom.json", "id: must be the file name, 'Kaboom', not 'kaboom'");
        ShouldBreak(TestCatalog.WithText("KABOOM.JSON", Text(Kaboom)), Kaboom, "the file is there twice");
        ShouldBreak(TestCatalog.WithText("big_boom.json", Rename(Kaboom, "big_boom")), "big_boom.json", "kebab-case");
        ShouldBreak(TestCatalog.WithText("kaboom.txt", "{}"), "kaboom.txt", "is not a file of the catalog");
        ShouldBreak(TestCatalog.WithText("_notes.json", "{}"), "_notes.json", "is not a file of the catalog");
    }

    [Fact]
    public void TheOrder_ListsEveryScenarioOnce()
    {
        ShouldBreak(TestCatalog.Without("_order.json"), "_order.json", "the file is missing");
        ShouldBreak("_order.json", root => root.AsArray().RemoveAt(0), "does not list the scenario kaboom");
        ShouldBreak("_order.json", root => root.AsArray().Add("big-finale"), "lists 'big-finale', which has no file big-finale.json");
        ShouldBreak("_order.json", root => root.AsArray().Add("kaboom"), "lists the scenario 'kaboom' twice");
        ShouldBreak(TestCatalog.WithText("_order.json", """{ "order": [] }"""), "_order.json", "must be an array");

        // a new scenario is not played until the order names it
        ShouldBreak(TestCatalog.WithText("big-finale.json", Rename(Kaboom, "big-finale")), "_order.json", "does not list the scenario big-finale");
    }

    [Fact]
    public void AFile_IsJson_WithTheMembersOfAScenario()
    {
        ShouldBreak(TestCatalog.WithText(Kaboom, "{ \"id\": \"kaboom\", "), Kaboom, "is not JSON");
        ShouldBreak(TestCatalog.WithText(Kaboom, "[]"), Kaboom, "must be an object");
        ShouldBreak(Kaboom, root => root["titel"] = "A typo", "the member 'titel' is not known");
        ShouldBreak(Kaboom, root => root.AsObject().Remove("story"), "the member 'story' is missing");
        ShouldBreak(Kaboom, root => root["teaser"] = " ", "teaser: must be a text that is not empty");
        ShouldBreak(Kaboom, root => root["title"] = 42, "title: must be a text");
        ShouldBreak(TestCatalog.WithText(Kaboom, Text(Kaboom).Replace("\"teaser\":", "\"title\": \"Twice\", \"teaser\":", StringComparison.Ordinal)), Kaboom, "the member 'title' is there twice");
    }

    [Fact]
    public void TheLevel_IsATypeNameOfTheProject_OrKeyValue()
    {
        ShouldBreak(Kaboom, root => root["level"] = "Usage", "level: must be one of Solution, Company, Application, Department, AppUsage, Job, JobInstance, KeyValue");
        ShouldBreak(Kaboom, root => root["level"] = "application", "level: must be one of");

        foreach (var level in ScenarioCatalog.Levels)
        {
            ScenarioCatalog.Load(TestCatalog.With(Kaboom, root => root["level"] = level)).Find("kaboom")!.Level.ShouldBe(level);
        }
    }

    [Theory]
    [InlineData("0")]
    [InlineData("121")]
    [InlineData("-5")]
    [InlineData("1.5")]
    [InlineData("\"60\"")]
    [InlineData("null")]
    public void TheHold_IsAWholeNumberFromOneToOneHundredAndTwenty(string value)
    {
        ShouldBreak(Kaboom, root => root["holdSeconds"] = JsonNode.Parse(value), "holdSeconds: must be a whole number from 1 to 120");
    }

    [Fact]
    public void TheHold_MayBeOneOrOneHundredAndTwenty()
    {
        ScenarioCatalog.Load(TestCatalog.With(Kaboom, root => root["holdSeconds"] = 1)).Find("kaboom")!.HoldSeconds.ShouldBe(1);
        ScenarioCatalog.Load(TestCatalog.With(Kaboom, root => root["holdSeconds"] = 120)).Find("kaboom")!.HoldSeconds.ShouldBe(120);
    }

    [Fact]
    public void AScenario_HasSteps_WithIdsOfTheirOwn()
    {
        ShouldBreak(Kaboom, root => root["steps"] = new JsonArray(), "steps: must have at least one step");
        ShouldBreak(NineLives, root => Step(root, 1)["id"] = "ten-lives", "steps: the step id 'ten-lives' is there twice");
        ShouldBreak(Kaboom, root => Step(root).Remove("explain"), "steps[0]: the member 'explain' is missing");
        ShouldBreak(Kaboom, root => Step(root)["note"] = "?", "steps[0]: the member 'note' is not known");
    }

    [Fact]
    public void TheOutcome_IsAcceptedOrRefused_AndDecidesTheRestore()
    {
        ShouldBreak(Kaboom, root => Step(root)["outcome"] = "Rejected", "steps[0].outcome: must be one of Accepted, Refused");
        ShouldBreak(Kaboom, root => Step(root)["outcome"] = "accepted", "steps[0].outcome: must be one of Accepted, Refused");

        // an Accepted step without a restore would stay on the stage
        ShouldBreak(Kaboom, root => Write(root).Remove("restore"), "steps[0].write: the member 'restore' is missing");

        // a Refused step stores nothing: a restore of it would be a write of its own
        ShouldBreak(
            NineLives,
            root => Write(root)["restore"] = JsonNode.Parse("""[{ "op": "replace", "path": "/hr/survivalTracking/livesPerEmployee", "value": 9 }]"""),
            "steps[0].write.restore: a Refused step stores nothing, so it has no restore");
    }

    // If the platform takes the write of a Refused step after all, another step of the scenario must put it back.
    [Fact]
    public void WhatARefusedStepWrites_IsRestoredByAnotherStepOfTheScenario()
    {
        ShouldBreak(Kaboom, root => MakeRefused(root), "steps[0]: a Refused step has no restore, so another step of the scenario must restore what it writes");
        ShouldBreak(NineLives, root => Write(root)["key"] = "usg.globex.hr", "steps[0]: a Refused step has no restore");
        ShouldBreak(NineLives, root => Write(root)["apply"]![0]!["path"] = "/hr/leave/baseDays", "steps[0]: a Refused step has no restore");

        static void MakeRefused(JsonNode root)
        {
            Step(root)["outcome"] = "Refused";
            Write(root).Remove("restore");
        }
    }

    [Fact]
    public void TheKind_IsOneOfTheThreeWrites()
    {
        ShouldBreak(Kaboom, root => Write(root)["kind"] = "SchemaSet", "steps[0].write.kind: must be one of ConfigurationPatch, AnnotationPatch, KeyValueSet");
        ShouldBreak(Kaboom, root => Write(root)["key"] = "usg.acme.crm/../../default", "steps[0].write.key: must be a key");
        ShouldBreak(Kaboom, root => Write(root)["key"] = string.Empty, "steps[0].write.key: must be a text that is not empty");
        ShouldBreak(Kaboom, root => Write(root)["force"] = true, "steps[0].write: the member 'force' is not known");
    }

    [Fact]
    public void AConfigurationPatch_IsAJsonPatchOfReplaceOperations_WithTheSamePathsInBoth()
    {
        ShouldBreak(Kaboom, root => Write(root)["apply"] = new JsonObject { ["crm"] = "KABOOM" }, "steps[0].write.apply: must be an array");
        ShouldBreak(Kaboom, root => Write(root)["apply"] = new JsonArray(), "steps[0].write.apply: must have at least one operation");
        ShouldBreak(Kaboom, root => Operation(root, "apply")["op"] = "add", "steps[0].write.apply[0]: the op must be replace");
        ShouldBreak(Kaboom, root => Operation(root, "apply")["op"] = "remove", "steps[0].write.apply[0]: the op must be replace");
        ShouldBreak(Kaboom, root => Operation(root, "apply").Remove("value"), "steps[0].write.apply[0]: the member 'value' is missing");
        ShouldBreak(Kaboom, root => Operation(root, "apply")["from"] = "/crm", "steps[0].write.apply[0]: the member 'from' is not known");
        ShouldBreak(Kaboom, root => Operation(root, "apply")["path"] = "crm/tickets/prefix", "steps[0].write.apply[0].path: must be a JSON pointer");
        ShouldBreak(Kaboom, root => Operation(root, "apply")["path"] = "/", "steps[0].write.apply[0].path: must be a JSON pointer");

        // the restore must put back exactly what the apply wrote
        ShouldBreak(Kaboom, root => Operation(root, "restore")["path"] = "/crm/tickets/suffix", "steps[0].write.restore: must write the same as apply (/crm/tickets/prefix), not /crm/tickets/suffix");
        ShouldBreak(
            Kaboom,
            root => Write(root)["apply"]!.AsArray().Add(JsonNode.Parse("""{ "op": "replace", "path": "/crm/tickets/autoAttachSootSample", "value": false }""")),
            "steps[0].write.restore: must write the same as apply");
        ShouldBreak(
            Kaboom,
            root => Write(root)["apply"]!.AsArray().Add(JsonNode.Parse("""{ "op": "replace", "path": "/crm/tickets/prefix", "value": "BANG" }""")),
            "steps[0].write.apply: writes '/crm/tickets/prefix' twice");
    }

    [Fact]
    public void AnAnnotationPatch_IsAMergePatchOfValuesIsDisabledOrExpiresAt_WithTheSameMembersInBoth()
    {
        ShouldBreak(SlowSkates, root => Write(root)["apply"] = new JsonArray(), "steps[0].write.apply: must be an object");
        ShouldBreak(SlowSkates, root => Write(root)["apply"] = new JsonObject(), "steps[0].write.apply: must change at least one of Values, IsDisabled and ExpiresAt");
        ShouldBreak(SlowSkates, root => Write(root)["apply"]!["Title"] = "Faster skates", "steps[0].write.apply: the member 'Title' is not known");
        ShouldBreak(SlowSkates, root => Write(root)["apply"]!["Values"] = new JsonObject(), "steps[0].write.apply.Values: must name at least one value");
        ShouldBreak(SlowSkates, root => Write(root)["apply"]!["IsDisabled"] = "yes", "steps[0].write.apply.IsDisabled: must be true or false");
        ShouldBreak(SlowSkates, root => Write(root)["apply"]!["ExpiresAt"] = 2027, "steps[0].write.apply.ExpiresAt: must be a time as text, or null");

        // the restore names the same members and the same values
        ShouldBreak(SlowSkates, root => Write(root)["restore"] = new JsonObject { ["IsDisabled"] = false }, "steps[0].write.restore: must write the same as apply (Values/topSpeedKmh), not IsDisabled");
        ShouldBreak(SlowSkates, root => Write(root)["restore"]!["Values"] = new JsonObject { ["headcount"] = 23 }, "steps[0].write.restore: must write the same as apply (Values/topSpeedKmh), not Values/headcount");
    }

    [Fact]
    public void AKeyValueSet_IsAValueAndItsContentType()
    {
        ShouldBreak(WestCoast, root => Write(root)["apply"]!.AsObject().Remove("ContentType"), "steps[0].write.apply: the member 'ContentType' is missing");
        ShouldBreak(WestCoast, root => Write(root)["apply"]!["Value"] = 42, "steps[0].write.apply.Value: must be a text");
        ShouldBreak(WestCoast, root => Write(root)["apply"]!["Protection"] = "Standard", "steps[0].write.apply: the member 'Protection' is not known");
        ShouldBreak(WestCoast, root => Write(root)["restore"] = "East Coast", "steps[0].write.restore: must be an object");
    }

    [Fact]
    public void AnEffect_NamesAnApplicationItsTenants_AndTheSamePathsBeforeAndAfter()
    {
        ShouldBreak(Kaboom, root => Effect(root)["app"] = "erp", "steps[0].effects[0].app: must be one of cad, crm, hr, social");
        ShouldBreak(Kaboom, root => Effect(root)["tenants"] = new JsonArray(), "steps[0].effects[0].tenants: must name at least one tenant");
        ShouldBreak(Kaboom, root => Effect(root)["baseline"] = new JsonObject(), "steps[0].effects[0].baseline: must name at least one path of the settings");
        ShouldBreak(Kaboom, root => Effect(root)["expect"]!.AsObject().Remove("tickets.numberFormat"), "steps[0].effects[0].expect: must have the same paths as baseline (tickets.prefix, tickets.numberFormat)");
        ShouldBreak(Kaboom, root => Effect(root)["expect"]!["tickets.queue"] = "boom", "steps[0].effects[0].expect: must have the same paths as baseline");
        ShouldBreak(Kaboom, root => Effect(root)["unchanged"]!.AsArray().Add("exe.acme.crm.rocket-skates"), "steps[0].effects[0].unchanged: 'exe.acme.crm.rocket-skates' is a tenant of the effect");
        ShouldBreak(Kaboom, root => Effect(root).Remove("note"), "steps[0].effects[0]: the member 'note' is missing");
        ShouldBreak(Kaboom, root => Step(root).Remove("effects"), "steps[0]: the member 'effects' is missing");

        // nothing to show as untouched is fine, and so is a step without an effect
        ScenarioCatalog.Load(TestCatalog.With(Kaboom, root => Effect(root).Remove("unchanged"))).Find("kaboom")!.Steps[0].Effects[0].Unchanged.ShouldBeEmpty();
        ScenarioCatalog.Load(TestCatalog.With(Kaboom, root => Step(root)["effects"] = new JsonArray())).Find("kaboom")!.Steps[0].Effects.ShouldBeEmpty();
    }

    [Fact]
    public void AnAdminLink_StaysBelowTheViewOfTheAdminUi_AndNeverListsVersions()
    {
        ShouldBreak(Kaboom, root => Admin(root)["path"] = "/modeling/compare?key=usg.acme.crm", "admin[0].path: must be a path below the view of the admin UI");
        ShouldBreak(Kaboom, root => Admin(root)["path"] = "https://evil.example/compare", "admin[0].path: must be a path below the view of the admin UI");
        ShouldBreak(Kaboom, root => Admin(root)["path"] = "../default/configurations/usg.acme.crm", "admin[0].path: must be a path below the view of the admin UI");
        ShouldBreak(Kaboom, root => Admin(root)["path"] = "configurations/usg.acme.crm/versions", "admin[0].path: must not lead to the list of versions");
        ShouldBreak(Kaboom, root => Admin(root).Remove("label"), "admin[0]: the member 'label' is missing");
        ShouldBreak(Kaboom, root => root.AsObject().Remove("admin"), "the member 'admin' is missing");
    }

    [Fact]
    public void TheBaseline_IsAppliedOnly()
    {
        const string baseline = "_baseline.json";

        ShouldBreak(TestCatalog.Without(baseline), baseline, "the file is missing");
        ShouldBreak(baseline, root => root["writes"]![0]!["restore"] = new JsonObject { ["ExpiresAt"] = "2027-04-01T00:00:00-07:00" }, "writes[0].restore: the baseline is applied only");
        ShouldBreak(baseline, root => root["writes"]![0]!["kind"] = "AnnotationDelete", "writes[0].kind: must be one of");
        ShouldBreak(baseline, root => root["writes"]![1]!["apply"]!["Labels"] = new JsonArray(), "writes[1].apply: the member 'Labels' is not known");
        ShouldBreak(baseline, root => root["writes"]![1]!.AsObject().Remove("explain"), "writes[1]: the member 'explain' is missing");

        // a stage that needs no baseline has an empty one
        ScenarioCatalog.Load(TestCatalog.With(baseline, root => root["writes"] = new JsonArray())).Baseline.ShouldBeEmpty();
    }

    // The service does not start with a catalog that breaks a rule, and says which file and which rule.
    [Fact]
    public void ACatalogThatBreaksARule_StopsTheService()
    {
        var broken = new FixedScenarioSource(TestCatalog.With(Kaboom, root => root["holdSeconds"] = 600));
        using var host = DirectorTestHost.Create(catalog: broken);

        var failure = Should.Throw<ScenarioCatalogException>(host.Start);

        failure.FileName.ShouldBe(Kaboom);
        failure.Rule.ShouldBe("holdSeconds: must be a whole number from 1 to 120.");
        failure.Message.ShouldBe("The catalog of scenarios is not valid. kaboom.json: holdSeconds: must be a whole number from 1 to 120.");
    }

    private static string Text(string fileName)
    {
        return TestCatalog.Files().Single(file => file.Name == fileName).Content;
    }

    // The text of a scenario under another id.
    private static string Rename(string fileName, string id)
    {
        var root = JsonNode.Parse(Text(fileName))!;
        root["id"] = id;
        return root.ToJsonString();
    }

    private static JsonObject Step(JsonNode root, int index = 0)
    {
        return root["steps"]![index]!.AsObject();
    }

    private static JsonObject Write(JsonNode root)
    {
        return Step(root)["write"]!.AsObject();
    }

    private static JsonObject Operation(JsonNode root, string body)
    {
        return Write(root)[body]![0]!.AsObject();
    }

    private static JsonObject Effect(JsonNode root)
    {
        return Step(root)["effects"]![0]!.AsObject();
    }

    private static JsonObject Admin(JsonNode root)
    {
        return root["admin"]![0]!.AsObject();
    }

    private static void ShouldBreak(string fileName, Action<JsonNode> change, string rule)
    {
        ShouldBreak(TestCatalog.With(fileName, change), fileName, rule);
    }

    private static void ShouldBreak(IReadOnlyList<ScenarioFile> files, string fileName, string rule)
    {
        var failure = Should.Throw<ScenarioCatalogException>(() => ScenarioCatalog.Load(files));

        failure.FileName.ShouldBe(fileName);
        failure.Rule.ShouldContain(rule);
        failure.Message.ShouldStartWith($"The catalog of scenarios is not valid. {fileName}: ");
    }
}

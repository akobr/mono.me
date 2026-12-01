using System.IO.Abstractions;
using System.Text.Json;

using _42.Platform.Exhibition.Apps.Shared.UnitTests.Stage;
using _42.Platform.Exhibition.Apps.Shared.UnitTests.Support;
using _42.Platform.Storyteller;

namespace _42.Platform.Exhibition.Apps.Shared.UnitTests;

// What the tests of the applications share (the folder Support): the catalog as they read it, and the comparison of
// the values of an answer.
public class TestSupportTests
{
    private static readonly string[] Apps = ["cad", "crm", "hr", "social"];

    [Fact]
    public void TheCatalog_IsTheTenScenarios_AndTheBaseline()
    {
        var catalog = ScenarioCatalog.Load(new FileSystem());

        catalog.Scenarios.Select(scenario => scenario.Id).ShouldBe(
            ["contract-over", "gif-freeze", "gravity-on", "hang-time", "kaboom", "more-leave", "nine-lives", "rebrand-acme", "slow-skates", "west-coast"]);
        catalog.Baseline.Select(write => (write.Kind, write.Key)).ShouldBe(
            [("AnnotationPatch", "exe.acme.crm.rocket-skates"), ("AnnotationPatch", "exe.globex.social.doomsday-ux")]);
    }

    [Fact]
    public void EveryEffect_NamesAnApplication_AndTheSamePathsBeforeAndAfter()
    {
        var effects = ScenarioCatalog.Load(new FileSystem()).Scenarios.SelectMany(scenario => scenario.Steps).SelectMany(step => step.Effects).ToList();

        effects.ShouldNotBeEmpty();
        effects.ShouldAllBe(effect => Apps.Contains(effect.App));
        effects.ShouldAllBe(effect => effect.Tenants.Count > 0 && effect.Baseline.Keys.SequenceEqual(effect.Expect.Keys));
    }

    [Theory]
    [InlineData("cad", new[] { "gravity-on", "hang-time", "rebrand-acme" })]
    [InlineData("crm", new[] { "contract-over", "kaboom", "rebrand-acme", "slow-skates" })]
    [InlineData("hr", new[] { "more-leave", "nine-lives", "rebrand-acme" })]
    [InlineData("social", new[] { "gif-freeze", "west-coast" })]
    public void EveryApplication_HasItsScenarios(string app, string[] scenarios)
    {
        CatalogEffects.ScenariosOf(app).ShouldBe(scenarios);
    }

    // The baseline clears the two dates of the set, so every AppUsage is active for good.
    [Fact]
    public void TheBaseline_OnTheStage_KeepsEveryAppUsageActive()
    {
        var fileSystem = new FileSystem();
        var stage = ExhibitStage.Load(fileSystem);
        var later = ExhibitStage.BaselineNow.AddYears(5);

        stage.GetStatus("exe.acme.crm.rocket-skates", later).ShouldBe(AnnotationStatus.Expired);
        ScenarioCatalog.Load(fileSystem).ApplyBaseline(stage);

        stage.AnnotationKeys.Where(key => key.StartsWith("exe.", StringComparison.Ordinal))
            .ShouldAllBe(key => stage.GetStatus(key, later) == AnnotationStatus.Active);
    }

    [Theory]
    [InlineData("27", "27.0", true)]
    [InlineData("0", "0.0", true)]
    [InlineData("9.81", "9.81", true)]
    [InlineData("27", "28", false)]
    [InlineData("27", "\"27\"", false)]
    [InlineData("\"BOOM\"", "\"BOOM\"", true)]
    [InlineData("\"BOOM\"", "\"boom\"", false)]
    [InlineData("true", "true", true)]
    [InlineData("true", "false", false)]
    [InlineData("null", "null", true)]
    [InlineData("[1,2]", "[1.0,2]", true)]
    [InlineData("[1,2]", "[2,1]", false)]
    [InlineData("[1,2]", "[1,2,3]", false)]
    [InlineData("{\"a\":1,\"b\":2}", "{\"b\":2,\"a\":1.0}", true)]
    [InlineData("{\"a\":1}", "{\"a\":1,\"b\":2}", false)]
    public void Values_AreComparedAsTheSpaComparesThem(string left, string right, bool equal)
    {
        JsonValues.AreEqual(Parse(left), Parse(right)).ShouldBe(equal);
    }

    [Fact]
    public void Differences_AreNamedByTheirPaths()
    {
        var before = Parse("""{"tickets":{"prefix":"BOOM","categories":["a","b"]},"seats":23,"countdown":{"endsAt":"1"}}""");
        var after = Parse("""{"tickets":{"prefix":"KABOOM","categories":["a","c"]},"seats":23.0,"countdown":{"endsAt":"2"},"more":true}""");

        JsonValues.Differences(before, after, "settings").ShouldBe(
            ["settings.tickets.prefix", "settings.tickets.categories", "settings.countdown.endsAt", "settings.more"]);
    }

    [Fact]
    public void TheValueOfATenant_IsItsStatus_OrAPathOfItsSettings()
    {
        var tenant = Parse("""{"key":"k","status":"Active","settings":{"tickets":{"prefix":"BOOM"},"status":"not this"}}""");

        JsonValues.OfTenant(tenant, "status")!.Value.GetString().ShouldBe("Active");
        JsonValues.OfTenant(tenant, "tickets.prefix")!.Value.GetString().ShouldBe("BOOM");
        JsonValues.OfTenant(tenant, "tickets.missing").ShouldBeNull();
        JsonValues.OfTenant(Parse("""{"key":"k","status":"Active"}"""), "tickets.prefix").ShouldBeNull();
    }

    private static JsonElement Parse(string json)
    {
        using var document = JsonDocument.Parse(json);
        return document.RootElement.Clone();
    }
}

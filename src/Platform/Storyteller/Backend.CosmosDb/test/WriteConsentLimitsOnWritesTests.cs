#nullable enable

using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using _42.Platform.Storyteller.Accessing;
using _42.Platform.Storyteller.Annotating;
using _42.Platform.Storyteller.Configuring;
using _42.Platform.Storyteller.KeyValues;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using Newtonsoft.Json.Linq;
using Xunit;

namespace _42.Platform.Storyteller.Backend.CosmosDb.UnitTests;

// What a write consent never allows, at the writes it covers (424-335). What counts as a binding is tested with
// WriteConsentLimits; here every write that forgets to ask it fails. A test enters the scope as ActorRestrictionMiddleware
// does, around the call of the service. Every test works in its own project.
public class WriteConsentLimitsOnWritesTests(Startup startup)
    : BaseTestsClass(startup)
{
    private const string Org = TestConstants.Organization;
    private const string View = Constants.DefaultViewName;
    private const string ConfigurationKind = "configuration";
    private const string TemplateKind = "template";

    // The person, through the app that may write.
    private static readonly AuditActor Actor = AuditActor.Account("user_ada", "Ada") with { Via = "mcp", ViaClient = "client_assistant" };

    private IAnnotationService Annotations => Context.Services.GetRequiredService<IAnnotationService>();

    private IConfigurationService Configurations => Context.Services.GetRequiredService<IConfigurationService>();

    private IConfigurationSchemaService Schemas => Context.Services.GetRequiredService<IConfigurationSchemaService>();

    private IConfigurationTemplateService Templates => Context.Services.GetRequiredService<IConfigurationTemplateService>();

    private IKeyValueService KeyValues => Context.Services.GetRequiredService<IKeyValueService>();

    [Theory]
    [InlineData(ConfigurationKind)]
    [InlineData(TemplateKind)]
    public async Task EveryWriteOfADocument_RefusesANewBinding_AndStoresNothing(string kind)
    {
        var document = await OpenAsync(kind, $"wcl-new-{kind}");
        await document.SetAsync("""{ "password": "@secret(db.password)", "old": "@secret(db.old)", "list": ["plain", "@secret(a)"] }""");
        await document.SetAsync("""{ "$remove": ["$.old"] }""");

        using (WriteConsentScope.Enter())
        {
            await ShouldNotBeEnoughAsync(() => document.SetAsync("""{ "title": "@secret(db.password)" }"""));

            // a directive brings a binding to a new place, and the body holds none: the result is what counts
            await ShouldNotBeEnoughAsync(() => document.SetAsync("""{ "$patch": [{ "op": "copy", "from": "/password", "path": "/title" }] }"""));
            await ShouldNotBeEnoughAsync(() => document.SetAsync("""{ "$remove": ["$.list[0]"] }"""));

            await ShouldNotBeEnoughAsync(() => document.PatchAsync("""[{ "op": "add", "path": "/title", "value": "@secret(db.password)" }]"""));

            // a stored directive would run in the next merge write of the person, where nobody checks what it adds
            await ShouldNotBeEnoughAsync(() => document.PatchAsync("""[{ "op": "add", "path": "/$patch", "value": [{ "op": "copy", "from": "/password", "path": "/title" }] }]"""));

            await ShouldNotBeEnoughAsync(() => document.RestoreAsync(1));
        }

        (await document.GetVersionsAsync()).Select(version => version.Version).Should().Equal(1u, 2u);
        await ShouldHoldAsync(document, 2, """{ "password": "@secret(db.password)", "list": ["plain", "@secret(a)"] }""");

        // the person themselves may bring the binding back
        await document.RestoreAsync(1);
        (await document.GetVersionsAsync()).Should().HaveCount(3);
    }

    [Theory]
    [InlineData(ConfigurationKind)]
    [InlineData(TemplateKind)]
    public async Task ADocumentThatIsNotThere_IsWrittenAndRestoredWithoutABinding(string kind)
    {
        var document = await OpenAsync(kind, $"wcl-create-{kind}");
        await document.SetAsync("""{ "password": "@secret(db.password)" }""");
        (await document.DeleteAsync()).Should().BeTrue();

        using var scope = WriteConsentScope.Enter();

        await ShouldNotBeEnoughAsync(() => document.SetAsync("""{ "password": "@secret(db.password)" }"""));
        await ShouldNotBeEnoughAsync(() => document.SetAsync("""{ "$patch": [{ "op": "add", "path": "/password", "value": "@secret(db.password)" }] }"""));
        await ShouldNotBeEnoughAsync(() => document.RestoreAsync(1));
        (await document.GetVersionsAsync()).Select(version => version.Version).Should().Equal(1u);

        await document.SetAsync("""{ "host": "localhost", "region": "@public(db.region)" }""");
        await ShouldHoldAsync(document, 2, """{ "host": "localhost", "region": "@public(db.region)" }""");
    }

    [Theory]
    [InlineData(ConfigurationKind)]
    [InlineData(TemplateKind)]
    public async Task AStoredBinding_Stays_WhileTheValuesAroundItChange(string kind)
    {
        var document = await OpenAsync(kind, $"wcl-kept-{kind}");
        await document.SetAsync("""{ "password": "@secret(db.password)", "host": "localhost" }""");

        using var scope = WriteConsentScope.Enter();

        await document.SetAsync("""{ "host": "one", "region": "@public(db.region)" }""");
        await document.PatchAsync("""[{ "op": "replace", "path": "/host", "value": "two" }]""");
        await ShouldHoldAsync(document, 3, """{ "password": "@secret(db.password)", "host": "two", "region": "@public(db.region)" }""");

        // the restored version holds the binding at the place where it still is
        await document.RestoreAsync(1);
        await ShouldHoldAsync(document, 4, """{ "password": "@secret(db.password)", "host": "localhost" }""");
    }

    // Creating a deleted key again would lose what can still be restored: its description, its values, its configuration.
    // Outside a consent it is allowed (CosmosAnnotationLifecycleTests).
    [Fact]
    public async Task ADeletedAnnotation_IsNotCreatedAgain_AndCanStillBeRestored()
    {
        const string project = "wcl-deleted";
        await Annotations.CreateAnnotationsAsync(Org, [Model(project, "sbt.shop") with { Description = "Sells." }, Model(project, "usg.shop.web")], Actor);
        await Configurations.CreateOrUpdateConfigurationAsync(Key(project, "sbt.shop"), JObject.Parse("""{ "a": 1 }"""), Actor);
        await Annotations.DeleteAnnotationAsync(Key(project, "sbt.shop"));

        using var scope = WriteConsentScope.Enter();

        await ShouldBeDeletedAsync(() => Annotations.SetAnnotationAsync(Org, Model(project, "sbt.shop"), Actor));
        await ShouldBeDeletedAsync(() => Annotations.SetAnnotationAsync(Org, Model(project, "usg.shop.api"), Actor));
        await ShouldBeDeletedAsync(() => Annotations.CreateAnnotationsAsync(Org, [Model(project, "sbt.shop")], Actor));
        await ShouldBeDeletedAsync(() => Annotations.CreateAnnotationsFromStringAsync(Org, project, View, ["shop.api"], Actor));
        (await Annotations.GetAnnotationAsync(Key(project, "rst.api"))).Should().BeNull("a refused write creates no ancestor either");

        var restored = await Annotations.RestoreAnnotationsAsync(Org, project, View, [AnnotationKey.Parse("sbt.shop")], Actor, includeDescendants: true);

        restored.Failed.Should().BeEmpty();
        restored.CreatedKeys.Should().BeEmpty();
        restored.Annotations.Select(annotation => annotation.AnnotationKey).Should().BeEquivalentTo("sbt.shop", "usg.shop.web");
        (await Annotations.GetAnnotationAsync(Key(project, "sbt.shop")))!.Description.Should().Be("Sells.");
        (await Configurations.GetRawConfigurationAsync(Key(project, "sbt.shop")))!.Content["a"]!.Value<int>().Should().Be(1);

        // what is restored can be written, and so can a new key
        (await Annotations.SetAnnotationAsync(Org, Model(project, "sbt.shop") with { Title = "Shop" }, Actor)).Title.Should().Be("Shop");
        (await Annotations.SetAnnotationAsync(Org, Model(project, "usg.shop.api"), Actor)).AnnotationKey.Should().Be("usg.shop.api");
    }

    // An envelope of a configuration can put a value of an annotation in its result, whose bindings run too.
    [Fact]
    public async Task TheValuesOfAnAnnotation_TakeNoNewBinding()
    {
        const string project = "wcl-values";
        var stored = Model(project, "sbt.shop") with { Values = new Dictionary<string, object> { ["token"] = "@secret(a)", ["plan"] = "free" } };
        await Annotations.SetAnnotationAsync(Org, stored, Actor);
        var marker = (await Annotations.GetAnnotationWithMarkerAsync(Key(project, "sbt.shop"))).Marker;
        var bound = Model(project, "sbt.new") with { Values = new Dictionary<string, object> { ["plan"] = "@secret(a)" } };

        using var scope = WriteConsentScope.Enter();

        await ShouldNotBeEnoughAsync(() => Annotations.SetAnnotationAsync(Org, bound, Actor));
        await ShouldNotBeEnoughAsync(() => Annotations.CreateAnnotationsAsync(Org, [bound], Actor));
        await ShouldNotBeEnoughAsync(() => Annotations.SetAnnotationAsync(Org, stored with { Values = new Dictionary<string, object> { ["token"] = "@secret(a)", ["plan"] = "@secret(a)" } }, Actor));
        await ShouldNotBeEnoughAsync(() => PatchValuesAsync(project, """{ "plan": "@secret(a)" }"""));

        (await Annotations.ExistAnnotationAsync(Key(project, "sbt.new"))).Should().BeFalse();
        (await Annotations.GetAnnotationWithMarkerAsync(Key(project, "sbt.shop"))).Marker.Should().Be(marker);

        await PatchValuesAsync(project, """{ "plan": "pro" }""");
        var values = (await Annotations.GetAnnotationAsync(Key(project, "sbt.shop")))!.Values!;
        values["plan"].ToString().Should().Be("pro");
        values["token"].ToString().Should().Be("@secret(a)", "a binding that was there stays");
    }

    // A consent covers the write of a schema, and nothing checks its content: a schema only judges a document, so a binding
    // in it never comes to a configuration.
    [Fact]
    public async Task ABindingInASchema_NeverBecomesAValueOfAConfiguration()
    {
        const string project = "wcl-schema";
        var key = Key(project, "rst.crm");
        await Annotations.CreateAnnotationAsync(Org, Model(project, "rst.crm"), Actor);
        var schema = JObject.Parse("""
            {
              "type": "object",
              "default": { "whole": "@secret(db.password)" },
              "properties": {
                "byDefault": { "type": "string", "default": "@secret(db.password)", "examples": ["@secret(db.password)"] },
                "byConst": { "const": "@secret(db.password)" },
                "nested": { "type": "object", "properties": { "password": { "type": "string", "default": "@secret(db.password)" } } }
              }
            }
            """);

        using (WriteConsentScope.Enter())
        {
            await Schemas.SetSchemaAsync(Org, project, View, AnnotationTypeCodes.Responsibility, schema, Actor, force: false);
            await Configurations.CreateOrUpdateConfigurationAsync(key, JObject.Parse("""{ "nested": {}, "host": "sql-1" }"""), Actor);
        }

        var expected = JObject.Parse("""{ "nested": {}, "host": "sql-1" }""");
        JToken.DeepEquals((await Configurations.GetConfigurationVersionContentAsync(key, 1))!.Content, expected).Should().BeTrue();
        JToken.DeepEquals((await Configurations.GetResolvedConfigurationWithSecretsAsync(key))!.Content, expected).Should().BeTrue();
    }

    // An application reads the pair and resolves a reference to a secret with its own rights; an envelope may emit the value.
    [Fact]
    public async Task APublicPair_TakesNeitherABindingNorAReferenceToASecret()
    {
        const string project = "wcl-pairs";
        var caller = KeyValueCaller.WithoutSecrets(Actor);
        await KeyValues.SetAsync(Org, project, View, "db.host", Public("localhost"), caller);

        using var scope = WriteConsentScope.Enter();

        await ShouldNotBeEnoughAsync(() => KeyValues.SetAsync(Org, project, View, "db.host", Public("@secret(db.password)"), caller));
        await ShouldNotBeEnoughAsync(() => KeyValues.SetAsync(Org, project, View, "db.password", Public("@secret(db.password)"), caller));
        await ShouldNotBeEnoughAsync(() => KeyValues.SetAsync(Org, project, View, "db.password", Public("https://acme.vault.azure.net/secrets/db", KeyValueContentTypes.SecretReference), caller));

        // the application that reads the pair knows a reference by its text alone
        await ShouldNotBeEnoughAsync(() => KeyValues.SetAsync(Org, project, View, "db.password", Public("kv://acme/db-password"), caller));

        (await KeyValues.GetAsync(Org, project, View, "db.host", new KeyValueReadOptions(), caller))!.Value.Should().Be("localhost");
        (await KeyValues.GetAsync(Org, project, View, "db.password", new KeyValueReadOptions(), caller)).Should().BeNull();

        (await KeyValues.SetAsync(Org, project, View, "db.host", Public("sql-1"), caller)).Version.Should().Be(2);
    }

    private static KeyValueWrite Public(string value, string? contentType = null) => new()
    {
        Protection = KeyValueProtection.Public,
        Value = value,
        ContentType = contentType,
    };

    private static FullKey Key(string project, string key)
    {
        return FullKey.Create(AnnotationKey.Parse(key), Org, project, View);
    }

    private static Annotation Model(string project, string key)
    {
        return AnnotationFactory.CreateDefault(AnnotationKey.Parse(key), project, View);
    }

    private static async Task ShouldNotBeEnoughAsync(Func<Task> write)
    {
        (await write.Should().ThrowAsync<AccessDeniedException>()).Which.ErrorCode.Should().Be(ErrorCodes.WriteConsentNotEnough);
    }

    private static async Task ShouldBeDeletedAsync(Func<Task> write)
    {
        (await write.Should().ThrowAsync<ConflictException>()).Which.ErrorCode.Should().Be(ErrorCodes.AnnotationDeleted);
    }

    private static async Task ShouldHoldAsync(Document document, uint version, string json)
    {
        var content = await document.GetContentAsync(version);
        JToken.DeepEquals(content, JObject.Parse(json)).Should().BeTrue("version {0} holds {1}", version, content);
    }

    private Task PatchValuesAsync(string project, string json)
    {
        var patch = AnnotationPatch.Merge(new JsonObject { ["Values"] = JsonNode.Parse(json) });
        return Annotations.PatchAnnotationAsync(Key(project, "sbt.shop"), patch, Actor, AnnotationWriteCondition.None);
    }

    private async Task<Document> OpenAsync(string kind, string project)
    {
        const string type = AnnotationTypeCodes.Execution;

        if (kind == TemplateKind)
        {
            return new Document(
                json => Templates.CreateOrUpdateTemplateAsync(Org, project, View, type, JObject.Parse(json), Actor),
                json => Templates.PatchTemplateAsync(Org, project, View, type, JArray.Parse(json), Actor),
                version => Templates.RestoreTemplateVersionAsync(Org, project, View, type, version, Actor),
                () => Templates.DeleteTemplateAsync(Org, project, View, type),
                () => Templates.GetTemplateVersionsAsync(Org, project, View, type),
                async version => (await Templates.GetTemplateVersionContentAsync(Org, project, View, type, version))?.Content);
        }

        var key = Key(project, "rst.crm");
        await Annotations.CreateAnnotationAsync(Org, Model(project, "rst.crm"), Actor);
        return new Document(
            json => Configurations.CreateOrUpdateConfigurationAsync(key, JObject.Parse(json), Actor),
            json => Configurations.PatchConfigurationAsync(key, JArray.Parse(json), Actor),
            version => Configurations.RestoreConfigurationVersionAsync(key, version, Actor),
            () => Configurations.ClearConfigurationAsync(key, Actor),
            () => Configurations.GetConfigurationVersionsAsync(key),
            async version => (await Configurations.GetConfigurationVersionContentAsync(key, version))?.Content);
    }

    // The configuration of an annotation or the template of a type: the writes a consent covers, and what they leave.
    private sealed record Document(
        Func<string, Task> SetAsync,
        Func<string, Task> PatchAsync,
        Func<uint, Task> RestoreAsync,
        Func<Task<bool>> DeleteAsync,
        Func<Task<IReadOnlyCollection<ConfigurationVersion>>> GetVersionsAsync,
        Func<uint, Task<JObject?>> GetContentAsync);
}

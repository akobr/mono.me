using System.Net;
using _42.Platform.Storyteller.Sdk.Configuring.UnitTests.References;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Primitives;

namespace _42.Platform.Storyteller.Sdk.Configuring.UnitTests.Engine;

public sealed class SectionsTests : IDisposable
{
    private const string Whole = """
        {
          "App": { "Name": "one", "Port": 80 },
          "Auth": { "Provider": "Keycloak" },
          "MachineAuth": { "Federation": { "AllowPrivateNetworks": true } }
        }
        """;

    private readonly EngineFixture _fixture = new();

    [Fact]
    public void OnlyTheSections_ReachTheConfiguration_IgnoringCase()
    {
        Respond(Whole, EngineFixture.Tag(1));

        var (root, _) = _fixture.Build(options => options.Sections = ["app"]);

        root["App:Name"].ShouldBe("one");
        root["app:port"].ShouldBe("80");
        root["Auth:Provider"].ShouldBeNull();
        root["MachineAuth:Federation:AllowPrivateNetworks"].ShouldBeNull();
        root.AsEnumerable().Select(pair => pair.Key).ShouldAllBe(key => key.StartsWith("App", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void TheMembersLeftOut_AreNotValidated()
    {
        // A name with ':' and names that collide ignoring case make a document invalid, but not outside the sections.
        Respond("""{ "App": { "Name": "one" }, "Odd:Name": 1, "dup": 1, "DUP": 2 }""", EngineFixture.Tag(1));

        var (root, engine) = _fixture.Build(options => options.Sections = ["App"]);

        root["App:Name"].ShouldBe("one");
        engine.Status.IsDegraded.ShouldBeFalse();
    }

    // Two spellings of one section are both kept, so the rules of a whole document apply to them: they merge.
    [Fact]
    public void TwoSpellingsOfASection_Merge()
    {
        Respond("""{ "App": { "Name": "one" }, "APP": { "Port": 81 }, "Auth": { "Provider": "AuthKit" } }""", EngineFixture.Tag(1));

        var (root, _) = _fixture.Build(options => options.Sections = ["App"]);

        root["App:Name"].ShouldBe("one");
        root["App:Port"].ShouldBe("81");
        root["Auth:Provider"].ShouldBeNull();
    }

    [Fact]
    public void AnInvalidSection_StillFailsTheDocument()
    {
        Respond("""{ "App": { "Name": "one", "NAME": "two" } }""", EngineFixture.Tag(1));

        Should.Throw<StorytellerConfigurationException>(() => _fixture.Build(options => options.Sections = ["App"]))
            .Message.ShouldContain("not valid");
    }

    [Fact]
    public async Task AReferenceLeftOut_IsNeverResolved_AlsoWhenTheSecretsAreResolvedAgain()
    {
        var resolver = new FakeResolver();
        resolver.Secrets["kv://vault/app-secret"] = "app";
        resolver.Secrets["kv://vault/db-password"] = "db";
        Respond("""{ "App": { "Secret": "kv://vault/app-secret" }, "Db": { "Password": "kv://vault/db-password" } }""", EngineFixture.Tag(1));
        var (root, engine) = _fixture.Build(options =>
        {
            options.Sections = ["App"];
            options.ReferenceResolver = resolver;
            options.RefreshInterval = TimeSpan.Zero;
            options.SecretRefreshInterval = TimeSpan.FromHours(1);
        });

        root["App:Secret"].ShouldBe("app");
        root["Db:Password"].ShouldBeNull();

        // The rotation of a 304 applies the sections too.
        _fixture.Time.Advance(TimeSpan.FromHours(2));
        _fixture.RespondNotModified(EngineFixture.Tag(1));
        (await engine.TryRefreshAsync()).ShouldBeTrue();

        resolver.Resolved.ShouldBe(["kv://vault/app-secret", "kv://vault/app-secret"]);
        resolver.Asked.ShouldNotContain("kv://vault/db-password");
        root["Db:Password"].ShouldBeNull();
    }

    [Fact]
    public async Task A200ThatChangesOnlyAMemberLeftOut_RaisesNoReload()
    {
        Respond(Whole, EngineFixture.Tag(1));
        var (root, engine) = _fixture.Build(options => options.Sections = ["App"]);
        var reloads = 0;
        using var listener = ChangeToken.OnChange(root.GetReloadToken, () => reloads++);

        Respond(Whole.Replace("Keycloak", "AuthKit", StringComparison.Ordinal), EngineFixture.Tag(2), version: 4);
        (await engine.TryRefreshAsync()).ShouldBeTrue();

        reloads.ShouldBe(0);
        engine.Status.ETag.ShouldBe(EngineFixture.Tag(2));
    }

    [Fact]
    public async Task TheMembersLeftOut_AreLoggedOncePerNewDocument_WithoutValues()
    {
        Respond(Whole, EngineFixture.Tag(1));
        var (_, engine) = _fixture.Build(options => options.Sections = ["App"]);

        var leftOut = LeftOutEntries().ShouldHaveSingleItem();
        leftOut.Level.ShouldBe(LogLevel.Information);
        leftOut.Message.ShouldContain(TestDocuments.Key);
        leftOut.Message.ShouldContain("2 top-level members");
        leftOut.Message.ShouldContain("$.Auth, $.MachineAuth");
        leftOut.Message.ShouldNotContain("Keycloak");

        // A 304 keeps the document.
        _fixture.RespondNotModified(EngineFixture.Tag(1));
        (await engine.TryRefreshAsync()).ShouldBeTrue();
        LeftOutEntries().Count.ShouldBe(1);

        // A new document is reported again, also when the sections hold the same.
        Respond(Whole.Replace("Keycloak", "AuthKit", StringComparison.Ordinal), EngineFixture.Tag(2), version: 4);
        (await engine.TryRefreshAsync()).ShouldBeTrue();
        LeftOutEntries().Count.ShouldBe(2);
    }

    [Fact]
    public void ManyMembersLeftOut_AreCountedAndCapped()
    {
        var members = string.Join(", ", Enumerable.Range(1, 25).Select(index => $"\"m{index}\": {index}"));
        Respond($$"""{ "App": { "Name": "one" }, {{members}} }""", EngineFixture.Tag(1));

        _fixture.Build(options => options.Sections = ["App"]);

        var leftOut = LeftOutEntries().ShouldHaveSingleItem();
        leftOut.Message.ShouldContain("25 top-level members");
        leftOut.Message.ShouldContain("$.m20, …");
        leftOut.Message.ShouldNotContain("$.m21");
    }

    [Fact]
    public async Task ADocumentWhollyLeftOut_TurnsTheOriginToPlatform_AndSaysSo()
    {
        var (root, engine) = _fixture.Build(options =>
        {
            options.Startup = StorytellerStartup.Deferred;
            options.Sections = ["Exhibition"];
        });
        Respond("""{ "IsSystem": true, "Number": 42, "Text": "system" }""", EngineFixture.Tag(1));

        (await engine.TryRefreshAsync()).ShouldBeTrue();

        root.AsEnumerable().ShouldBeEmpty();
        var status = engine.Status;
        status.Origin.ShouldBe(StorytellerConfigurationOrigin.Platform);
        status.IsDegraded.ShouldBeFalse();
        _fixture.Logs.Entries.ShouldContain(entry => entry.Message.Contains("Loaded the configuration") && entry.Message.Contains("from the platform"));
        LeftOutEntries().ShouldHaveSingleItem().Message.ShouldContain("$.IsSystem, $.Number, $.Text");
    }

    [Fact]
    public void AnUnboundBinding_IsReportedOnlyInsideTheSections()
    {
        Respond("""{ "App": { "User": "@secret(app-user)" }, "Other": { "User": "@secret(other-user)" } }""", EngineFixture.Tag(1));

        _fixture.Build(options => options.Sections = ["App"]);

        var warning = _fixture.Logs.Entries.Where(entry => entry.Level == LogLevel.Warning).ShouldHaveSingleItem();
        warning.Message.ShouldContain("$.App.User");
        warning.Message.ShouldNotContain("$.Other");
    }

    // The cache keeps the whole document; a start from it takes the sections too.
    [Theory]
    [InlineData(StorytellerStartup.Deferred)]
    [InlineData(StorytellerStartup.Blocking)]
    public void AStartFromTheCache_TakesTheSectionsOnly(StorytellerStartup startup)
    {
        Respond(Whole, EngineFixture.Tag(1));
        ((IDisposable)new ConfigurationBuilder()
            .AddStoryteller(_fixture.Configure(options => options.CacheDirectory = EngineFixture.CacheDirectory))
            .Build()).Dispose();

        _fixture.Http.Respond(HttpStatusCode.ServiceUnavailable);
        var (root, engine) = _fixture.Build(options =>
        {
            options.Startup = startup;
            options.Optional = true;
            options.CacheDirectory = EngineFixture.CacheDirectory;
            options.Sections = ["App"];
        });

        engine.Status.Origin.ShouldBe(StorytellerConfigurationOrigin.Cache);
        root["App:Name"].ShouldBe("one");
        root["Auth:Provider"].ShouldBeNull();
        root["MachineAuth:Federation:AllowPrivateNetworks"].ShouldBeNull();
    }

    [Fact]
    public async Task TheDocumentService_ReturnsTheWholeDocument()
    {
        var container = _fixture.Track(new ServiceCollection()
            .AddStorytellerDocuments(_fixture.Configure(options => options.Sections = ["App"]))
            .BuildServiceProvider());
        Respond(Whole, EngineFixture.Tag(1));

        var document = await container.GetRequiredService<IStorytellerDocuments>().GetAsync(TestDocuments.Key);

        document.Configuration["Auth:Provider"].ShouldBe("Keycloak");
        document.Configuration["App:Name"].ShouldBe("one");
    }

    public void Dispose()
    {
        _fixture.Dispose();
    }

    private List<RecordingLoggerFactory.LogEntry> LeftOutEntries()
    {
        return [.. _fixture.Logs.Entries.Where(entry => entry.Message.Contains("outside the sections"))];
    }

    private void Respond(string content, string etag, long version = 3)
    {
        _fixture.Http.Respond(
            HttpStatusCode.OK,
            TestDocuments.Json(content, version),
            ("ETag", etag),
            ("Cache-Control", EngineFixture.PrivateNoCache));
    }
}

using System.IO.Abstractions.TestingHelpers;
using _42.Platform.Storyteller.Sdk.Configuring.Settings;
using _42.Platform.Storyteller.Sdk.Resilience;

namespace _42.Platform.Storyteller.Sdk.Configuring.UnitTests.Settings;

public class StartupAndSectionsSettingsTests
{
    private readonly Dictionary<string, string?> _environment = new()
    {
        ["STORYTELLER_ENDPOINT"] = TestDocuments.Endpoint,
        ["STORYTELLER_KEY"] = TestDocuments.Key,
    };

    [Fact]
    public void ByDefault_TheStartupBlocks_AndTheWholeDocumentIsTaken()
    {
        var settings = Read();

        settings.Startup.ShouldBe(StorytellerStartup.Blocking);
        settings.Sections.ShouldBeNull();
    }

    [Fact]
    public void ADeferredStartup_IsTaken()
    {
        Read(options => options.Startup = StorytellerStartup.Deferred).Startup.ShouldBe(StorytellerStartup.Deferred);
    }

    [Fact]
    public void AnUndefinedStartup_IsRefused()
    {
        ShouldFail(options => options.Startup = (StorytellerStartup)7).Message.ShouldContain("Startup");
    }

    [Fact]
    public void TheSections_AreAFrozenCopyThatIgnoresCase()
    {
        var sections = new List<string> { "App", "app", "Exhibition" };

        var settings = Read(options => options.Sections = sections);
        sections.Add("Auth");

        var copy = settings.Sections.ShouldNotBeNull();
        copy.Count.ShouldBe(2);
        copy.ShouldContain("APP");
        copy.ShouldContain("exhibition");
        copy.ShouldNotContain("Auth");
    }

    [Fact]
    public void NoSections_AreRefused()
    {
        ShouldFail(options => options.Sections = []).Message.ShouldContain("at least one section");
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("  ")]
    [InlineData(" App")]
    [InlineData("App ")]
    [InlineData("App:Name")]
    public void ASectionThatIsNoTopLevelName_IsRefused(string? section)
    {
        var exception = ShouldFail(options => options.Sections = ["Exhibition", section!]);

        exception.Message.ShouldContain("Sections");
        exception.Message.ShouldContain("top-level members");
    }

    [Fact]
    public void TheDocumentService_IgnoresTheStartupAndTheSections()
    {
        var settings = SettingsReader.ReadForDocuments(Options(options =>
        {
            options.Startup = (StorytellerStartup)7;
            options.Sections = [];
        }));

        settings.Startup.ShouldBe(StorytellerStartup.Blocking);
        settings.Sections.ShouldBeNull();
    }

    [Fact]
    public void GetEnvironmentVariable_IsTheSourceOfEveryVariable_TheCredentialsIncluded()
    {
        var asked = new List<string>();
        var variables = new Dictionary<string, string?>
        {
            ["STORYTELLER_ENDPOINT"] = "https://other.example.com/api",
            ["STORYTELLER_KEY"] = "@other.project.default.rst.app",
            ["STORYTELLER_REFRESH_INTERVAL"] = "5m",
            ["STORYTELLER_API_KEY"] = "2s.YWNtZTpiaWxsaW5nOm1hY2hpbmUtMQ.k3y-s3cret",
        };

        var settings = SettingsReader.Read(
            new StorytellerConfigurationOptions
            {
                GetEnvironmentVariable = name =>
                {
                    asked.Add(name);
                    return variables.GetValueOrDefault(name);
                },
                FileSystem = new MockFileSystem(),
            },
            requireKey: true);

        settings.Endpoint.ShouldBe(new Uri("https://other.example.com/api"));
        settings.Key.ShouldNotBeNull().ToString().ShouldBe("@other.project.default.rst.app");
        settings.RefreshInterval.ShouldBe(TimeSpan.FromMinutes(5));
        settings.Credential.ShouldNotBeNull();
        asked.ShouldContain("STORYTELLER_API_KEY");
    }

    [Fact]
    public void AVariableTheFunctionHides_IsUnset()
    {
        _environment["STORYTELLER_CACHE_DIR"] = "/var/cache/storyteller";
        _environment["STORYTELLER_OPTIONAL"] = "not a boolean";

        var settings = Read(options =>
        {
            var visible = options.GetEnvironmentVariable!;
            options.GetEnvironmentVariable = name => name is "STORYTELLER_CACHE_DIR" or "STORYTELLER_OPTIONAL" ? null : visible(name);
        });

        settings.CacheDirectory.ShouldBeNull();
        settings.Optional.ShouldBeFalse();
    }

    private StorytellerConfigurationOptions Options(Action<StorytellerConfigurationOptions>? configure = null)
    {
        var options = TestOptions.Create(_environment);
        options.Resilience = new StorytellerResilienceOptions();
        configure?.Invoke(options);
        return options;
    }

    private StorytellerSettings Read(Action<StorytellerConfigurationOptions>? configure = null)
    {
        return SettingsReader.Read(Options(configure), requireKey: true);
    }

    private StorytellerConfigurationException ShouldFail(Action<StorytellerConfigurationOptions>? configure = null)
    {
        return Should.Throw<StorytellerConfigurationException>(() => Read(configure));
    }
}

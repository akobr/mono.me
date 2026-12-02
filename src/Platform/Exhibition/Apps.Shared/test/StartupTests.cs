using System.Net;

using _42.Platform.Exhibition.Apps.Shared.UnitTests.Sample;
using _42.Platform.Exhibition.Apps.Shared.UnitTests.Support;
using _42.Platform.Storyteller.Sdk.Configuring;
using _42.Platform.Storyteller.Sdk.Credentials;

using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace _42.Platform.Exhibition.Apps.Shared.UnitTests;

// The start of an application: it runs without the platform when the platform's settings are missing, and it stops
// with a message that names the setting when one of them is wrong.
public class StartupTests
{
    [Theory]
    [InlineData(false, null, "STORYTELLER_ENDPOINT")]
    [InlineData(true, "", "STORYTELLER_KEY")]
    [InlineData(false, "", "STORYTELLER_ENDPOINT")]
    public async Task WithoutTheEndpointOrTheKey_TheServiceStarts_SaysSoOnce_AndAnswers503(bool endpoint, string? key, string missing)
    {
        await using var host = await SampleHost.StartAsync(configure: options =>
        {
            options.Endpoint = endpoint;
            options.Key = key;
        });

        // The SPA wakes the service with GET /, which never needs the platform.
        var root = await host.GetAsync("/");
        root.Status.ShouldBe(HttpStatusCode.OK);
        root.Json.GetProperty("app").GetString().ShouldBe(SampleApp.AppName);

        for (var round = 0; round < 3; round++)
        {
            foreach (var path in new[] { "/api/app", "/api/tenants", $"/api/tenants/{SampleHost.RocketSkates}/configuration" })
            {
                var answer = await host.GetAsync(path);

                answer.Status.ShouldBe(HttpStatusCode.ServiceUnavailable);
                answer.IsProblem.ShouldBeTrue();
                answer.Code.ShouldBe("PlatformUnavailable");
                answer.Json.GetProperty("detail").GetString().ShouldBe(PlatformFailure.NotSetUp.Message);
            }

            var action = await host.PostAsync($"/api/tenants/{SampleHost.RocketSkates}/things", new { thing = SampleApp.Anvil }, Guid.NewGuid());
            (action.Status, action.Code).ShouldBe((HttpStatusCode.ServiceUnavailable, "PlatformUnavailable"));

            host.Advance(ExhibitionAppHost.PastIdle);
        }

        host.Platform.Calls.ShouldBeEmpty();

        // One line that names what is missing, and no line per request.
        var warnings = host.Logs.Of(LogLevel.Warning, "_42.Platform.Exhibition");
        warnings.Count.ShouldBe(1);
        warnings[0].Message.ShouldContain(missing);
        warnings[0].Message.ShouldContain("503 PlatformUnavailable");
    }

    [Fact]
    public async Task WithThePlatform_TheStartSaysWhereTheApplicationReads()
    {
        await using var host = await SampleHost.StartAsync();

        host.Logs.Of(LogLevel.Warning).ShouldBeEmpty();
        host.Logs.Of(LogLevel.Information, "_42.Platform.Exhibition").ShouldContain(line => line.Message.Contains("rst.crm in fourth-wall/toons-and-tyrants/stage", StringComparison.Ordinal));
    }

    // The first run of the deployment has the endpoint and no machine yet: the library then sends no credential, and
    // the platform answers 401 to everything.
    [Fact]
    public async Task WithoutACredential_TheServiceStarts_ReadsAnonymously_AndTakesARefusal()
    {
        Assert.SkipWhen(
            StorytellerVariables.Credentials.Any(name => !string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable(name))),
            "This machine has a STORYTELLER_* credential variable, which the library would read.");

        await using var host = await SampleHost.StartAsync(configure: options =>
            options.Services = services => services.Configure<StorytellerConfigurationOptions>(storyteller => storyteller.Credential = null));

        (await host.TenantsAsync()).Count.ShouldBe(3);
        host.Platform.Calls.ShouldNotBeEmpty();
        host.Platform.Calls.ShouldAllBe(call => !call.HasCredential);

        host.Platform.Fail(401);
        host.Advance(ExhibitionAppHost.PastIdle);
        var tenant = await host.TenantAsync(SampleHost.RocketSkates);

        tenant.GetProperty("read").GetProperty("stale").GetBoolean().ShouldBeTrue();
        tenant.GetProperty("read").GetProperty("error").GetProperty("code").GetString().ShouldBe(PlatformFailure.RefusedCode);
    }

    [Fact]
    public async Task WithACredential_EveryReadCarriesIt()
    {
        await using var host = await SampleHost.StartAsync();

        await host.TenantsAsync();

        host.Platform.Calls.ShouldNotBeEmpty();
        host.Platform.Calls.ShouldAllBe(call => call.HasCredential);
    }

    [Fact]
    public async Task APlatformThatRefusesFromTheStart_Is503()
    {
        await using var host = await SampleHost.StartAsync();
        host.Platform.Fail(401);

        var answer = await host.GetAsync("/api/tenants");

        (answer.Status, answer.Code).ShouldBe((HttpStatusCode.ServiceUnavailable, "PlatformUnavailable"));
        answer.Json.GetProperty("detail").GetString().ShouldBe(PlatformFailure.Refused.Message);
    }

    [Theory]
    [InlineData("@fourth-wall.toons-and-tyrants.stage.rst.hr", "rst.hr")]
    [InlineData("@fourth-wall.toons-and-tyrants.stage.exe.acme.crm.rocket-skates", "exe.acme.crm.rocket-skates")]
    [InlineData("@fourth-wall.toons-and-tyrants.stage.usg.acme.crm", "usg.acme.crm")]
    [InlineData("@fourth-wall.toons-and-tyrants.stage.rst.CRM", "rst.CRM")]
    public async Task AKeyOfAnotherSolution_StopsTheService_AndSaysWhichKeyItWants(string key, string named)
    {
        var exception = await Should.ThrowAsync<InvalidOperationException>(() => SampleHost.StartAsync(configure: options => options.Key = key));

        exception.Message.ShouldContain("STORYTELLER_KEY");
        exception.Message.ShouldContain($"'{named}'");
        exception.Message.ShouldContain("@{organization}.{project}.{view}.rst.crm");
    }

    [Theory]
    [InlineData("rst.crm")]
    [InlineData("fourth-wall.toons-and-tyrants.stage.rst.crm")]
    [InlineData("@fourth-wall.toons-and-tyrants.rst.crm")]
    [InlineData("@fourth-wall.toons-and-tyrants.stage")]
    [InlineData("crm")]
    public async Task AKeyThatIsNoFullKey_StopsTheService(string key)
    {
        var exception = await Should.ThrowAsync<InvalidOperationException>(() => SampleHost.StartAsync(configure: options => options.Key = key));

        exception.Message.ShouldBe("STORYTELLER_KEY must be a full key, @{organization}.{project}.{view}.rst.crm.");
    }

    // The library's own check, which names the property or the variable and never the value.
    [Theory]
    [InlineData("ftp://platform.example/api")]
    [InlineData("platform.example/api")]
    [InlineData("http://platform.example/api")]
    public async Task AnEndpointThatTheLibraryRefuses_StopsTheService(string endpoint)
    {
        var exception = await Should.ThrowAsync<InvalidOperationException>(
            () => SampleHost.StartAsync(configure: options => options.Settings["STORYTELLER_ENDPOINT"] = endpoint));

        exception.Message.ShouldStartWith("The application 'sample' cannot start with these settings of the platform.");
        exception.Message.ShouldNotContain(endpoint);
    }

    [Theory]
    [InlineData("Exhibition:Refresh:Live:Configuration", "00:00:00.5")]
    [InlineData("Exhibition:Refresh:Live:Tenants", "00:00:00")]
    [InlineData("Exhibition:Refresh:Idle:Configuration", "-00:00:30")]
    [InlineData("Exhibition:Refresh:Idle:Tenants", "3")]
    [InlineData("Exhibition:Refresh:WaitBudget", "00:00:00")]
    [InlineData("Exhibition:Refresh:WaitBudget", "00:00:00.5")]
    [InlineData("Exhibition:Refresh:WaitBudget", "2")]
    [InlineData("Exhibition:Director:Url", "director")]
    [InlineData("Exhibition:Director:Url", "ftp://director.example")]
    public async Task ASettingOutOfItsRange_StopsTheService_AndIsNamed(string name, string value)
    {
        var exception = await Should.ThrowAsync<OptionsValidationException>(() => SampleHost.StartAsync(configure: options => options.Settings[name] = value));

        exception.Message.ShouldContain(name);
    }

    [Fact]
    public async Task TheSpeeds_AreThreeAndFiveSeconds_AndHalfAMinuteAndAMinute_AndARequestWaitsTwoSeconds()
    {
        await using var host = await SampleHost.StartAsync();

        var refresh = host.Services.GetRequiredService<IOptions<ExhibitionRefreshOptions>>().Value;

        (refresh.Live.Configuration, refresh.Live.Tenants).ShouldBe((TimeSpan.FromSeconds(3), TimeSpan.FromSeconds(5)));
        (refresh.Idle.Configuration, refresh.Idle.Tenants).ShouldBe((TimeSpan.FromSeconds(30), TimeSpan.FromSeconds(60)));
        refresh.WaitBudget.ShouldBe(TimeSpan.FromSeconds(2));
        refresh.AlwaysLive.ShouldBeFalse();
    }

    [Fact]
    public async Task TheWaitBudget_IsASetting()
    {
        await using var host = await SampleHost.StartAsync(configure: options => options.Settings["Exhibition:Refresh:WaitBudget"] = "00:00:05");

        host.Services.GetRequiredService<IOptions<ExhibitionRefreshOptions>>().Value.WaitBudget.ShouldBe(TimeSpan.FromSeconds(5));
    }

    [Theory]
    [InlineData("red")]
    [InlineData("#FFF")]
    [InlineData("#12345G")]
    [InlineData("#1234567")]
    [InlineData("url(https://evil.example)")]
    public void AnApplicationWithoutAColorOfItsOwn_IsRefused(string color)
    {
        var builder = WebApplication.CreateBuilder();

        Should.Throw<ArgumentException>(() => builder.AddExhibitionApp(new ColorlessApp(color)));
    }

    // The choices are an object with a member per list. A bare list or a text is a mistake of the application, found
    // when it is registered and not by the SPA.
    [Fact]
    public void AnApplicationWhoseChoicesAreNoObject_IsRefused()
    {
        foreach (var choices in new object[] { new[] { SampleApp.Anvil, SampleApp.Piano }, "anvil", 3 })
        {
            var builder = WebApplication.CreateBuilder();

            var exception = Should.Throw<ArgumentException>(() => builder.AddExhibitionApp(new SampleApp(SampleHost.Crm, choices: choices)));

            exception.Message.ShouldStartWith("The choices of the application 'sample' must be an object with a member per list.");
        }
    }

    private sealed class ColorlessApp : ExhibitionApp<SampleSettings, SampleState>
    {
        public ColorlessApp(string color)
        {
            DefaultBrandColor = color;
        }

        public override string Name => "colorless";

        public override string DefaultBrandColor { get; }

        public override SampleState EmptyState(Tenant tenant)
        {
            return new SampleState([], 0);
        }

        public override SampleSettings ReadSettings(Tenant tenant, ConfigurationReader configuration)
        {
            return new SampleSettings(null, null, null);
        }

        public override void MapActions(ActionMap<SampleSettings, SampleState> actions)
        {
        }
    }
}

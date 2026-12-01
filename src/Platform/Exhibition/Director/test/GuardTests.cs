using System.Net;

using _42.Platform.Exhibition.Director.Hosting;
using _42.Platform.Exhibition.Director.Staging;
using _42.Platform.Exhibition.Director.UnitTests.Support;
using _42.Platform.Storyteller.Sdk.Credentials;

using Microsoft.Extensions.Options;

using static _42.Platform.Exhibition.Director.UnitTests.Support.DirectorTestHost;

namespace _42.Platform.Exhibition.Director.UnitTests;

// What the Director refuses to start with, and what it does without a machine: the open mode outside a developer's
// machine, a deployment that could not check a token, the view default as a stage, and a credential set by half.
public class GuardTests
{
    private const string Development = "Development";
    private const string Open = "Open";

    [Fact]
    public async Task InTheOpenMode_EveryCallerIsOneVisitor_WithoutAToken()
    {
        await using var host = await DirectorTestHost.StartAsync(Settings(("Director:Visitors:Mode", Open)), Development);

        // no Authorization header at all
        var id = await host.StartRunAsync("kaboom", token: string.Empty);
        await host.WaitForRunAsync(RunState.Applied);

        // and a header is not looked at: whoever calls is the same visitor, so anybody puts the run back
        using var response = await host.PostRestoreAsync(id, "the-anvil-is-not-a-token");
        response.StatusCode.ShouldBe(HttpStatusCode.Accepted);

        host.Platform!.KeyReads.ShouldBe(0);
        host.Logs.Text.ShouldContain("Director:Visitors:Mode is Open");
    }

    [Fact]
    public void TheOpenMode_OutsideDevelopment_StopsTheService()
    {
        using var host = DirectorTestHost.Create(Settings(("Director:Visitors:Mode", Open)));

        var failure = Should.Throw<OptionsValidationException>(host.Start);

        failure.Message.ShouldContain("Director:Visitors:Mode is Open");
        failure.Message.ShouldContain("Development environment only");
    }

    // A deployment whose environment says Development is still a deployment.
    [Theory]
    [InlineData("CONTAINER_APP_NAME", "prod-2sx-director-ca")]
    [InlineData("KUBERNETES_SERVICE_HOST", "10.0.0.1")]
    [InlineData("WEBSITE_SITE_NAME", "prod-2s-api-fa")]
    public void TheOpenMode_OnADeployedHost_StopsTheService(string variable, string value)
    {
        using var host = DirectorTestHost.Create(Settings(("Director:Visitors:Mode", Open), (variable, value)), Development);

        var failure = Should.Throw<OptionsValidationException>(host.Start);

        failure.Message.ShouldContain(variable);
        failure.Message.ShouldContain("never runs on a deployed host");
    }

    [Theory]
    [InlineData("Director:Visitors:Issuer", "Director:Visitors:Issuer is required")]
    [InlineData("Director:Visitors:JwksUri", "Director:Visitors:JwksUri or Director:Visitors:ClientId is required")]
    [InlineData("Director:Visitors:Audiences", "Director:Visitors:Audiences needs at least one audience")]
    public void OutsideDevelopment_TheDirectorDoesNotStart_WithoutAnIssuerAKeySourceAndAnAudience(string missing, string message)
    {
        var settings = Settings((missing, string.Empty));

        if (missing.EndsWith("Audiences", StringComparison.Ordinal))
        {
            settings = Settings(("Director:Visitors:Audiences:0", null), ("Director:Visitors:Audiences:1", null));
        }

        using var host = DirectorTestHost.Create(settings);

        Should.Throw<OptionsValidationException>(host.Start).Message.ShouldContain(message);
    }

    [Theory]
    [InlineData("Director:Visitors:JwksUri", "http://keys.example.com/jwks")]
    [InlineData("Director:Visitors:JwksUri", "/sso/jwks/client_test")]
    [InlineData("Director:Visitors:Issuer", "api.workos.com")]
    [InlineData("Director:Visitors:Audiences:1", " ")]
    public void ASettingOfTheVisitorsThatIsWrong_StopsTheService(string setting, string value)
    {
        using var host = DirectorTestHost.Create(Settings((setting, value)));

        Should.Throw<OptionsValidationException>(host.Start).Message.ShouldContain("Director:Visitors");
    }

    // The client id is enough: it names the key set of WorkOS, as the API finds it.
    [Fact]
    public void TheKeySet_IsTheOneOfTheWorkOsClient_UnlessItIsNamed()
    {
        new DirectorVisitorOptions { ClientId = "client_123" }.GetJwksUri().ShouldBe("https://api.workos.com/sso/jwks/client_123");
        new DirectorVisitorOptions { ClientId = "client_123", JwksUri = "https://auth.example.com/oauth2/jwks" }.GetJwksUri().ShouldBe("https://auth.example.com/oauth2/jwks");
        new DirectorVisitorOptions().GetJwksUri().ShouldBeEmpty();

        using var host = DirectorTestHost.Create(Settings(("Director:Visitors:JwksUri", string.Empty), ("Director:Visitors:ClientId", "client_test")));
        host.Start();
    }

    // A developer who has not set up a sign-in: the service runs, and nobody starts a run.
    [Fact]
    public async Task InDevelopment_WithoutTheSettingsOfTheVisitors_TheDirectorStarts_AndRefusesEveryToken()
    {
        var settings = Settings(
            ("Director:Visitors:Issuer", string.Empty),
            ("Director:Visitors:JwksUri", string.Empty),
            ("Director:Visitors:Audiences:0", null),
            ("Director:Visitors:Audiences:1", null));

        await using var host = await DirectorTestHost.StartAsync(settings, Development);

        using var response = await host.PostRunAsync("kaboom");
        response.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);

        (await host.GetScenariosAsync())["scenarios"]!.AsArray().Count.ShouldBe(10);
    }

    [Fact]
    public void TheViewDefault_OutsideDevelopment_StopsTheService()
    {
        using var host = DirectorTestHost.Create(Settings(("Director:Stage:View", "Default")));

        var failure = Should.Throw<OptionsValidationException>(host.Start);

        failure.Message.ShouldContain("Director:Stage:View is 'default'");
    }

    [Fact]
    public async Task TheViewDefault_InDevelopment_IsADevelopersOwnChoice()
    {
        using var host = DirectorTestHost.Create(Settings(("Director:Stage:View", "default")), Development);

        var scenarios = await host.GetScenariosAsync();

        Text(scenarios["stage"], "view").ShouldBe("default");
        Text(scenarios["scenarios"]![0]!["steps"]![0]!["apply"], "path").ShouldBe("/v1/fourth-wall/toons-and-tyrants/default/configuration/usg.acme.crm");
    }

    [Fact]
    public async Task TheStage_IsTheViewOfTheSettings()
    {
        using var host = DirectorTestHost.Create(Settings(
            ("Director:Stage:Organization", "acme-labs"),
            ("Director:Stage:Project", "playground"),
            ("Director:Stage:View", "rehearsal")));

        var scenarios = await host.GetScenariosAsync();

        scenarios["stage"]!.ToJsonString().ShouldBe("""{"organization":"acme-labs","project":"playground","view":"rehearsal"}""");
        Text(scenarios["scenarios"]![0]!["steps"]![0]!["restore"], "path").ShouldBe("/v1/acme-labs/playground/rehearsal/configuration/usg.acme.crm");
    }

    [Theory]
    [InlineData("Director:Stage:Organization", "")]
    [InlineData("Director:Stage:Project", "toons/tyrants")]
    [InlineData("Director:Stage:View", "the stage")]
    public void AStageThatIsNoName_StopsTheService(string setting, string value)
    {
        using var host = DirectorTestHost.Create(Settings((setting, value)));

        Should.Throw<OptionsValidationException>(host.Start).Message.ShouldContain(setting);
    }

    // The defaults are the exhibition's own project and its view of the stage.
    [Fact]
    public void TheDefaultStage_IsTheStageOfTheExhibition()
    {
        var stage = new DirectorStageOptions();

        (stage.Organization, stage.Project, stage.View).ShouldBe(("fourth-wall", "toons-and-tyrants", "stage"));
    }

    // With the endpoint and no credential variable (the first run of the deployment), and without the endpoint: the
    // Director starts, serves its catalog and its stage, and answers a run with 503.
    [Theory]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(false, false)]
    public async Task WithoutAMachine_TheDirectorServesTheCatalog_AndAnswersARunWithPlatformUnavailable(bool endpoint, bool credential)
    {
        using var host = DirectorTestHost.Create(Settings(
            (StorytellerVariables.ENDPOINT, endpoint ? "https://api.2s.invalid/api" : string.Empty),
            (StorytellerVariables.API_KEY, credential ? "2s.abc.def" : string.Empty)));

        var stage = await host.GetStageAsync();
        Text(stage, "state").ShouldBe(nameof(StageState.Free));
        stage["live"]!.GetValue<bool>().ShouldBeFalse();

        var scenarios = (await host.GetScenariosAsync())["scenarios"]!.AsArray();
        scenarios.Count.ShouldBe(10);
        scenarios.ShouldAllBe(scenario => !scenario!["available"]!.GetValue<bool>());
        Text(scenarios[0], "unavailable").ShouldBe("The Director has no key to the platform, so nothing can be played.");

        // the keys of the visitors are not reachable here, so the token is not what is asked: only the stage answers
        using var unknown = await host.PostRunAsync("kaboom", token: string.Empty);
        unknown.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);

        host.Logs.Text.ShouldContain("no endpoint or no credential");
    }

    [Fact]
    public async Task WithoutAMachine_AVisitorIsToldThatThePlatformIsUnavailable()
    {
        // a fake for the keys of the visitors only: the Director itself gets no credential
        await using var platform = await FakePlatform.StartAsync();

        using var host = DirectorTestHost.Create(Settings(
            (StorytellerVariables.ENDPOINT, platform.ApiUrl),
            ("Director:Visitors:JwksUri", platform.JwksUrl)));

        using var response = await host.PostRunAsync("kaboom");
        response.StatusCode.ShouldBe(HttpStatusCode.ServiceUnavailable);

        var problem = await ReadJsonAsync(response);
        problem.ToJsonString().ShouldBe(
            """{"type":"about:blank","title":"Service Unavailable","status":503,"code":"PlatformUnavailable","detail":"The Director has no key to the platform, so nothing can be played."}""");

        // a scenario that does not exist is still told so first
        using var missing = await host.PostRunAsync("no-such-scenario");
        missing.StatusCode.ShouldBe(HttpStatusCode.NotFound);

        platform.Writes.ShouldBeEmpty();
    }

    // A credential that is set by half stops the service, as it stops every client of the platform: the message names
    // the variables.
    [Fact]
    public void ACredentialSetByHalf_StopsTheService()
    {
        using var host = DirectorTestHost.Create(Settings(
            (StorytellerVariables.ENDPOINT, "https://api.2s.invalid/api"),
            (StorytellerVariables.CLIENT_ID, "client_01HALF")));

        var failure = Should.Throw<StorytellerAuthenticationException>(host.Start);

        failure.Reason.ShouldBe(StorytellerAuthenticationFailureReason.Configuration);
        failure.Message.ShouldContain(StorytellerVariables.CLIENT_ID);
    }

    [Theory]
    [InlineData("http://api.example.com/api")]
    [InlineData("api.2s.42for.net/api")]
    [InlineData("https://api.2s.42for.net/api?view=stage")]
    public void AnEndpointAgainstTheUrlRule_StopsTheService(string endpoint)
    {
        using var host = DirectorTestHost.Create(Settings((StorytellerVariables.ENDPOINT, endpoint)));

        Should.Throw<StorytellerAuthenticationException>(host.Start).Message.ShouldContain(StorytellerVariables.ENDPOINT);
    }

    private static Dictionary<string, string?> Settings(params (string Key, string? Value)[] settings)
    {
        return settings.ToDictionary(setting => setting.Key, setting => setting.Value);
    }
}

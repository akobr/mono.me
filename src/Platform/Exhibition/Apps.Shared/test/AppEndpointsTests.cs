using System.IO.Abstractions;
using System.Net;
using System.Text.Json;

using _42.Platform.Exhibition.Apps.Shared.UnitTests.Sample;
using _42.Platform.Exhibition.Apps.Shared.UnitTests.Stage;
using _42.Platform.Exhibition.Apps.Shared.UnitTests.Support;

using Microsoft.Extensions.DependencyInjection;

using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace _42.Platform.Exhibition.Apps.Shared.UnitTests;

// The endpoints that every application has, in the shapes that the SPA is built against.
public class AppEndpointsTests
{
    [Fact]
    public async Task Root_SaysWhoAnswers_WithoutAReadOfThePlatform()
    {
        await using var host = await SampleHost.StartAsync();

        var answer = await host.GetAsync("/");

        answer.Status.ShouldBe(HttpStatusCode.OK);
        Names(answer.Json).ShouldBe(["app", "solution", "version"]);
        answer.Json.GetProperty("app").GetString().ShouldBe(SampleApp.AppName);
        answer.Json.GetProperty("solution").GetString().ShouldBe("rst.crm");
        answer.Json.GetProperty("version").GetString().ShouldNotBeNullOrWhiteSpace();
        host.Platform.Calls.ShouldBeEmpty();
    }

    [Fact]
    public async Task App_SaysTheSolution_WhereItReads_AndHowOften()
    {
        await using var host = await SampleHost.StartAsync();

        var answer = await host.GetAsync("/api/app");

        // No "choices": the sample application publishes none, and a member without a value is absent, not null.
        answer.Status.ShouldBe(HttpStatusCode.OK);
        Names(answer.Json).ShouldBe(["app", "solution", "stage", "refresh", "now"]);
        answer.Json.GetProperty("app").GetString().ShouldBe(SampleApp.AppName);

        var solution = answer.Json.GetProperty("solution");
        Names(solution).ShouldBe(["key", "title", "description", "values"]);
        solution.GetProperty("key").GetString().ShouldBe("rst.crm");
        solution.GetProperty("title").GetString().ShouldBe("CRM");
        solution.GetProperty("description").GetString()!.ShouldStartWith("**Customer Relationship Management.**");
        solution.GetProperty("values").GetRawText().ShouldBe("""{"acronym":"CRM","fullName":"Customer Relationship Management","productOwner":"Dale Closer"}""");

        answer.Json.GetProperty("stage").GetRawText().ShouldBe("""{"organization":"fourth-wall","project":"toons-and-tyrants","view":"stage"}""");
        answer.Json.GetProperty("refresh").GetRawText().ShouldBe("""{"live":false,"liveConfigurationSeconds":3,"idleConfigurationSeconds":30}""");
        answer.Json.GetProperty("now").GetString().ShouldBe("2026-12-01T10:00:00Z");
    }

    // The fixed lists of an application, in its own shape: camelCase as every answer, and a member without a value
    // left out, as in the settings.
    [Fact]
    public async Task App_HasTheChoicesOfTheApplication_WhenItPublishesSome()
    {
        var choices = new SampleChoices([new SampleThing(SampleApp.Anvil, true), new SampleThing(SampleApp.Safe, false)], Note: null);
        await using var host = await SampleHost.StartAsync(choices: choices);

        var answer = await host.GetAsync("/api/app");

        answer.Status.ShouldBe(HttpStatusCode.OK);
        Names(answer.Json).ShouldBe(["app", "solution", "stage", "refresh", "choices", "now"]);
        answer.Json.GetProperty("choices").GetRawText().ShouldBe("""{"things":[{"id":"anvil","taken":true},{"id":"safe","taken":false}]}""");
    }

    // The choices are the application's own, written once when it is registered: the same for every caller and at
    // every time, whatever the platform says meanwhile.
    [Fact]
    public async Task TheChoices_AreTheSame_ForEveryCallerAndAtEveryTime()
    {
        var choices = new SampleChoices([new SampleThing(SampleApp.Piano, true)], "Mind the stairs.");
        await using var host = await SampleHost.StartAsync(choices: choices);

        var first = await host.GetAsync("/api/app", Guid.NewGuid());
        host.Advance(ExhibitionAppHost.PastIdle);
        var second = await host.GetAsync("/api/app");

        first.Json.GetProperty("choices").GetRawText().ShouldBe("""{"things":[{"id":"piano","taken":true}],"note":"Mind the stairs."}""");
        second.Json.GetProperty("choices").GetRawText().ShouldBe(first.Json.GetProperty("choices").GetRawText());
        second.Json.GetProperty("now").GetString().ShouldBe("2026-12-01T10:01:01Z");
    }

    [Fact]
    public async Task Tenants_AreTheTenantViews_WithTheTimeOfTheAnswer()
    {
        await using var host = await SampleHost.StartAsync();
        host.Advance(TimeSpan.FromMilliseconds(250));

        var answer = await host.GetAsync("/api/tenants");

        answer.Status.ShouldBe(HttpStatusCode.OK);
        Names(answer.Json).ShouldBe(["tenants", "live", "now"]);
        answer.Json.GetProperty("live").GetBoolean().ShouldBeFalse();
        answer.Json.GetProperty("now").GetString().ShouldBe("2026-12-01T10:00:00.250Z");

        var tenant = answer.Json.GetProperty("tenants")[0];
        Names(tenant).ShouldBe(["key", "company", "application", "department", "title", "status", "labels", "read", "settings", "state"]);
        tenant.GetProperty("key").GetString().ShouldBe(SampleHost.RocketSkates);
        tenant.GetProperty("company").GetString().ShouldBe("acme");
        tenant.GetProperty("application").GetString().ShouldBe("crm");
        tenant.GetProperty("department").GetString().ShouldBe("rocket-skates");
        tenant.GetProperty("title").GetString().ShouldBe("BoomDesk for Rocket Skates");
        tenant.GetProperty("status").GetString().ShouldBe("Active");
        tenant.GetProperty("labels").GetRawText().ShouldBe("""["production","renewal-due"]""");

        var read = tenant.GetProperty("read");
        Names(read).ShouldBe(["version", "etag", "readAt", "stale", "error"]);
        read.GetProperty("version").GetInt64().ShouldBe(1);
        read.GetProperty("etag").GetString()!.ShouldStartWith("W/\"");
        read.GetProperty("readAt").GetString().ShouldBe("2026-12-01T10:00:00.250Z");
        read.GetProperty("stale").GetBoolean().ShouldBeFalse();
        read.GetProperty("error").ValueKind.ShouldBe(JsonValueKind.Null);

        tenant.GetProperty("state").GetRawText().ShouldBe("""{"startedAt":null,"things":[],"pings":0}""");
    }

    // application, branding, support and features come first, the same for every application; its own follow.
    [Fact]
    public async Task TheSettings_AreTheCommonOnes_ThenTheApplicationsOwn()
    {
        await using var host = await SampleHost.StartAsync();

        var settings = (await host.TenantAsync(SampleHost.RocketSkates)).GetProperty("settings");

        Names(settings).ShouldBe(["application", "branding", "support", "features", "seats", "motto"]);
        settings.GetProperty("application").GetRawText().ShouldBe("""{"name":"BoomDesk","version":"3.14.0","url":"https://boomdesk.acme.example/v2"}""");
        settings.GetProperty("branding").GetRawText().ShouldBe("""{"primaryColor":"#E8412C","tagline":"Quality products. Questionable outcomes."}""");
        settings.GetProperty("support").GetRawText().ShouldBe("""{"tier":"platinum","responseMinutes":60}""");
        settings.GetProperty("features")[0].GetString().ShouldBe("accounts");
        settings.GetProperty("features").GetArrayLength().ShouldBe(10);
        settings.GetProperty("seats").GetInt32().ShouldBe(23);
    }

    // LooneyCAD has a license server and no url. What an Application does not have is absent, never null.
    [Fact]
    public async Task ASettingThatDoesNotApply_IsAbsent()
    {
        await using var host = await SampleHost.StartAsync(SampleHost.Cad);

        var tenant = await host.TenantAsync(SampleHost.AnvilLogistics);

        tenant.GetProperty("settings").GetProperty("application").GetRawText()
            .ShouldBe("""{"name":"LooneyCAD","version":"11.2","licenseServer":"licenses.acme.example:27000"}""");
        tenant.GetProperty("settings").TryGetProperty("hangTimeMs", out _).ShouldBeFalse();
        tenant.GetProperty("settings").GetRawText().ShouldNotContain("null");
    }

    // A math binding answers 128.0 for the seats of LairForce CRM. The setting is the whole number.
    [Fact]
    public async Task ANumberOfASetting_IsWrittenAsTheApplicationReadIt()
    {
        await using var host = await SampleHost.StartAsync();

        var tenant = await host.TenantAsync(SampleHost.TalentAcquisition);

        tenant.GetProperty("settings").GetProperty("seats").GetRawText().ShouldBe("128");
    }

    [Fact]
    public async Task Configuration_IsTheResolvedDocument_AsTheApplicationReadIt()
    {
        await using var host = await SampleHost.StartAsync();

        var answer = await host.GetAsync($"/api/tenants/{SampleHost.TalentAcquisition}/configuration");

        answer.Status.ShouldBe(HttpStatusCode.OK);
        Names(answer.Json).ShouldBe(["key", "version", "etag", "readAt", "stale", "content", "now"]);
        answer.Json.GetProperty("key").GetString().ShouldBe(SampleHost.TalentAcquisition);
        answer.Json.GetProperty("version").GetInt64().ShouldBe(1);
        answer.Json.GetProperty("readAt").GetString().ShouldBe("2026-12-01T10:00:00Z");
        answer.Json.GetProperty("stale").GetBoolean().ShouldBeFalse();
        answer.Json.GetProperty("now").GetString().ShouldBe("2026-12-01T10:00:00Z");

        var tenant = await host.TenantAsync(SampleHost.TalentAcquisition);
        answer.Json.GetProperty("etag").GetString().ShouldBe(tenant.GetProperty("read").GetProperty("etag").GetString());

        // Every member and every number as the platform wrote it; a secret that the machine may not read stays a binding.
        var content = answer.Json.GetProperty("content");
        var expected = await host.Stage.ResolveAsync(SampleHost.TalentAcquisition, ExhibitStage.BaselineNow);
        JsonDifferences.Find(expected, ParseAsWritten(content.GetRawText())).ShouldBeEmpty();
        content.GetProperty("appUsage").GetProperty("seats").GetRawText().ShouldBe("128.0");
        content.GetProperty("crm").GetProperty("ransom").GetProperty("defaultAmount").GetRawText().ShouldBe("100000000000");
        content.GetProperty("crm").GetProperty("ransom").GetProperty("escrowPin").GetString().ShouldBe("@secret(globex.lairforce.escrowPin)");
    }

    [Fact]
    public async Task TheCommittedResolvedDocuments_AreWhatTheApplicationReads()
    {
        await using var host = await SampleHost.StartAsync();
        var fileSystem = new FileSystem();

        foreach (var key in new[] { SampleHost.RocketSkates, SampleHost.TunnelPainting, SampleHost.TalentAcquisition })
        {
            var answer = await host.GetAsync($"/api/tenants/{key}/configuration");
            var path = fileSystem.Path.Combine(AppContext.BaseDirectory, "Fixtures", "stage", "resolved", $"{key}.resolved.json");

            // Without the baseline of the stage the fixtures are the set's, and the baseline changes no configuration.
            JsonDifferences.Find(ParseAsWritten(fileSystem.File.ReadAllText(path)), ParseAsWritten(answer.Json.GetProperty("content").GetRawText())).ShouldBeEmpty();
        }
    }

    [Theory]
    [InlineData("not-a-guid")]
    [InlineData("0f8fad5bd9cb469fa16570867728950e")]
    [InlineData("{0f8fad5b-d9cb-469f-a165-70867728950e}")]
    [InlineData("0f8fad5b-d9cb-469f-a165-70867728950e, 7c9e6679-7425-40de-944b-e07fc1f90ae7")]
    public async Task ASessionThatIsNoGuid_Is400_OnAReadToo(string session)
    {
        await using var host = await SampleHost.StartAsync();

        var answer = await host.SendAsync(new HttpRequestMessage(HttpMethod.Get, "/api/tenants"), session);

        answer.Status.ShouldBe(HttpStatusCode.BadRequest);
        answer.IsProblem.ShouldBeTrue();
        answer.Code.ShouldBe("InvalidInput");
        host.Platform.Calls.ShouldBeEmpty();
    }

    [Fact]
    public async Task ARead_WithASessionThatDidNothing_AnswersTheEmptyState_AndStartsNoSession()
    {
        await using var host = await SampleHost.StartAsync();

        for (var index = 0; index < 50; index++)
        {
            var tenants = await host.TenantsAsync(Guid.NewGuid());
            tenants.ShouldAllBe(tenant => tenant.GetProperty("state").GetRawText() == """{"startedAt":null,"things":[],"pings":0}""");
        }

        host.Services.GetRequiredService<SessionStore<SampleState>>().Count.ShouldBe(0);
    }

    [Fact]
    public async Task AnUnknownRoute_IsAProblemToo()
    {
        await using var host = await SampleHost.StartAsync();

        var answer = await host.PostAsync($"/api/tenants/{SampleHost.RocketSkates}/explosions", new { thing = SampleApp.Anvil }, Guid.NewGuid());

        answer.Status.ShouldBe(HttpStatusCode.NotFound);
        answer.IsProblem.ShouldBeTrue();
        answer.Code.ShouldBe("NotFound");
    }

    private static string[] Names(JsonElement json)
    {
        return [.. json.EnumerateObject().Select(member => member.Name)];
    }

    // Dates stay the strings they are.
    private static JToken ParseAsWritten(string json)
    {
        using var reader = new JsonTextReader(new StringReader(json)) { DateParseHandling = DateParseHandling.None };
        return JToken.Load(reader);
    }
}

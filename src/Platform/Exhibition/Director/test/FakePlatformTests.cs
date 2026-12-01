using System.Net;
using System.Text;

using _42.Platform.Exhibition.Director.UnitTests.Support;
using _42.Platform.Storyteller.Sdk;

using Newtonsoft.Json.Linq;

namespace _42.Platform.Exhibition.Director.UnitTests;

// The fake API of these tests where a wrong fake would prove nothing: the refusal of a schema. The stage in memory has
// no schemas, so the fake checks the one schema that the catalog runs into, the file of the data set, with the
// platform's schema engine, and answers as the API does. The SDK that the Director writes with reads that answer as
// the API's schema error.
public class FakePlatformTests
{
    private const string ToonDayKey = "usg.acme.hr";
    private const string LivesPath = "/hr/survivalTracking/livesPerEmployee";

    [Fact]
    public async Task TenLives_AreRefusedByTheSchemaOfTheDataSet_WithTheBodyOfTheApi()
    {
        await using var platform = await FakePlatform.StartAsync();
        using var client = Client();

        using var response = await client.SendAsync(Patch(platform, 10), TestContext.Current.CancellationToken);

        response.StatusCode.ShouldBe(HttpStatusCode.Conflict);
        response.Content.Headers.ContentType!.MediaType.ShouldBe("application/json");
        (await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken)).ShouldBe(
            """{"Errors":[{"AnnotationKey":"usg.acme.hr","ViewName":"stage","Errors":["#/hr.survivalTracking.livesPerEmployee: NumberTooBig"]}],"Message":"One or more existing configurations are not compliant with the provided schema."}""");

        // refused before anything is stored
        platform.Stage.GetVersion(ToonDayKey).ShouldBe(1);
        platform.Stage.GetOwnConfiguration(ToonDayKey).SelectToken("hr.survivalTracking.livesPerEmployee")!.Value<int>().ShouldBe(9);
    }

    [Fact]
    public async Task TheSdk_ReadsTheRefusal_AsTheSchemaErrorOfTheApi()
    {
        await using var platform = await FakePlatform.StartAsync();
        using var client = Client();
        var sdk = new ConfigurationsApiClient(client) { BaseUrl = platform.ApiUrl };

        var exception = await Should.ThrowAsync<ApiException<SchemaValidationErrorResponse>>(() => sdk.PatchConfigurationAsync(
            platform.Stage.Organization,
            platform.Stage.Project,
            platform.Stage.View,
            ToonDayKey,
            force: null,
            Lives(10),
            TestContext.Current.CancellationToken));

        exception.StatusCode.ShouldBe(409);
        exception.Result.Message.ShouldBe(FakePlatform.SchemaMessage);
        exception.Result.ErrorCode.ShouldBeNull();

        var document = exception.Result.Errors.ShouldHaveSingleItem();
        (document.AnnotationKey, document.ViewName).ShouldBe((ToonDayKey, "stage"));
        document.Errors.ShouldBe([FakePlatform.TooManyLives]);
    }

    // The schema says one to nine, and the engine says what is wrong in its own words.
    [Theory]
    [InlineData("0", "#/hr.survivalTracking.livesPerEmployee: NumberTooSmall")]
    [InlineData("10", "#/hr.survivalTracking.livesPerEmployee: NumberTooBig")]
    [InlineData("1000000", "#/hr.survivalTracking.livesPerEmployee: NumberTooBig")]
    [InlineData("\"ten\"", "#/hr.survivalTracking.livesPerEmployee: IntegerExpected")]
    public async Task AValueOutsideTheSchema_IsRefusedInTheWordsOfTheSchemaEngine(string lives, string error)
    {
        await using var platform = await FakePlatform.StartAsync();
        using var client = Client();

        using var response = await client.SendAsync(Patch(platform, JToken.Parse(lives)), TestContext.Current.CancellationToken);

        response.StatusCode.ShouldBe(HttpStatusCode.Conflict);
        var body = JObject.Parse(await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
        body.SelectToken("Errors[0].Errors")!.Values<string>().ShouldBe([error]);
        platform.Stage.GetVersion(ToonDayKey).ShouldBe(1);
    }

    [Theory]
    [InlineData(1, 2)]
    [InlineData(3, 2)]
    [InlineData(8, 2)]
    [InlineData(9, 1)]
    public async Task OneToNineLives_AreStored_AndNineChangesNothing(int lives, int version)
    {
        await using var platform = await FakePlatform.StartAsync();
        using var client = Client();

        using var response = await client.SendAsync(Patch(platform, lives), TestContext.Current.CancellationToken);

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        platform.Stage.GetVersion(ToonDayKey).ShouldBe(version);
        platform.Stage.GetOwnConfiguration(ToonDayKey).SelectToken("hr.survivalTracking.livesPerEmployee")!.Value<int>().ShouldBe(lives);
    }

    // A view that was seeded without its schemas takes anything.
    [Fact]
    public async Task WithoutItsSchemas_TheViewTakesTenLives()
    {
        await using var platform = await FakePlatform.StartAsync();
        platform.EnforceSchema = false;
        using var client = Client();

        using var response = await client.SendAsync(Patch(platform, 10), TestContext.Current.CancellationToken);

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        platform.Stage.GetVersion(ToonDayKey).ShouldBe(2);
    }

    private static HttpClient Client()
    {
        var client = new HttpClient();
        client.DefaultRequestHeaders.TryAddWithoutValidation("Authorization", $"ApiKey {FakePlatform.ApiKey}");
        return client;
    }

    private static JArray Lives(JToken lives)
    {
        return [new JObject { ["op"] = "replace", ["path"] = LivesPath, ["value"] = lives }];
    }

    private static HttpRequestMessage Patch(FakePlatform platform, JToken lives)
    {
        var path = $"{platform.ApiUrl}/v1/{platform.Stage.Organization}/{platform.Stage.Project}/{platform.Stage.View}/configuration/{ToonDayKey}";

        return new HttpRequestMessage(HttpMethod.Patch, path)
        {
            Content = new StringContent(Lives(lives).ToString(Newtonsoft.Json.Formatting.None), Encoding.UTF8, "application/json-patch+json"),
        };
    }
}

using System.Net;

using _42.Platform.Exhibition.Shared.UnitTests.Support;

using Microsoft.Extensions.Options;

namespace _42.Platform.Exhibition.Shared.UnitTests;

// CORS for the SPA: the configured origins, GET and POST, the headers the SPA sends, and nothing for anybody else.
public sealed class CorsTests
{
    private const string Stranger = "https://elsewhere.test";

    [Fact]
    public async Task AllowedOrigin_MayReadTheAnswer()
    {
        await using var host = await ExhibitionTestHost.StartAsync();

        using var response = await host.Client.SendAsync(Requests.Get("/api/things", origin: ExhibitionTestHost.Origin));

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        response.Header("Access-Control-Allow-Origin").ShouldBe(ExhibitionTestHost.Origin);
        response.Header("Access-Control-Expose-Headers").ShouldBe("Retry-After");
        response.Header("Access-Control-Allow-Credentials").ShouldBeNull();
    }

    [Fact]
    public async Task Preflight_NamesTheMethodsTheHeadersAndOneHour()
    {
        await using var host = await ExhibitionTestHost.StartAsync();

        using var response = await host.Client.SendAsync(Requests.Preflight("/api/things", "POST", headers: "content-type,x-exhibition-session"));

        response.StatusCode.ShouldBe(HttpStatusCode.NoContent);
        response.Header("Access-Control-Allow-Origin").ShouldBe(ExhibitionTestHost.Origin);
        response.Header("Access-Control-Allow-Methods").ShouldBe("GET,POST");
        response.Header("Access-Control-Allow-Headers").ShouldBe("Content-Type,X-Exhibition-Session");
        response.Header("Access-Control-Max-Age").ShouldBe("3600");
        response.Header("Access-Control-Allow-Credentials").ShouldBeNull();
    }

    [Fact]
    public async Task Authorization_IsNotAllowedByDefault()
    {
        await using var host = await ExhibitionTestHost.StartAsync();

        using var response = await host.Client.SendAsync(Requests.Preflight("/api/things", "POST", headers: "authorization,content-type"));

        response.Header("Access-Control-Allow-Headers").ShouldNotBeNull().ShouldNotContain("Authorization", Case.Insensitive);
    }

    [Fact]
    public async Task Authorization_IsAllowedWhenTheOptionSaysSo()
    {
        await using var host = await ExhibitionTestHost.StartAsync(configure: options => options.AllowAuthorizationHeader = true);

        using var response = await host.Client.SendAsync(Requests.Preflight("/api/things", "POST", headers: "authorization,content-type"));

        response.Header("Access-Control-Allow-Headers").ShouldBe("Content-Type,X-Exhibition-Session,Authorization");
    }

    [Fact]
    public async Task OtherOrigin_GetsNoCorsHeader()
    {
        await using var host = await ExhibitionTestHost.StartAsync();

        using var read = await host.Client.SendAsync(Requests.Get("/api/things", origin: Stranger));
        using var preflight = await host.Client.SendAsync(Requests.Preflight("/api/things", "POST", origin: Stranger));

        // The request itself is answered: it is the browser that keeps the answer from the page.
        read.StatusCode.ShouldBe(HttpStatusCode.OK);
        read.Header("Access-Control-Allow-Origin").ShouldBeNull();
        preflight.Header("Access-Control-Allow-Origin").ShouldBeNull();
        preflight.Header("Access-Control-Allow-Methods").ShouldBeNull();
        preflight.Header("Access-Control-Allow-Headers").ShouldBeNull();
    }

    [Fact]
    public async Task NoConfiguredOrigin_MeansNoCrossOriginAccess()
    {
        await using var host = await ExhibitionTestHost.StartAsync(origins: []);

        using var read = await host.Client.SendAsync(Requests.Get("/api/things", origin: ExhibitionTestHost.Origin));
        using var preflight = await host.Client.SendAsync(Requests.Preflight("/api/things", "POST"));

        read.StatusCode.ShouldBe(HttpStatusCode.OK);
        read.Header("Access-Control-Allow-Origin").ShouldBeNull();
        preflight.Header("Access-Control-Allow-Origin").ShouldBeNull();
        preflight.Header("Access-Control-Allow-Methods").ShouldBeNull();
    }

    [Fact]
    public async Task SecondOrigin_IsAllowedToo()
    {
        await using var host = await ExhibitionTestHost.StartAsync(origins: [ExhibitionTestHost.Origin, "http://localhost:5183"]);

        using var response = await host.Client.SendAsync(Requests.Get("/api/things", origin: "http://localhost:5183"));

        response.Header("Access-Control-Allow-Origin").ShouldBe("http://localhost:5183");
    }

    // A deployment writes the setting from a URL, which may end with a slash, and an entry it has no value for yet.
    [Fact]
    public async Task Origins_AreReadWithoutATrailingSlashAndWithoutEmptyEntries()
    {
        await using var host = await ExhibitionTestHost.StartAsync(origins: [string.Empty, $"{ExhibitionTestHost.Origin}/"]);

        using var response = await host.Client.SendAsync(Requests.Get("/api/things", origin: ExhibitionTestHost.Origin));

        response.Header("Access-Control-Allow-Origin").ShouldBe(ExhibitionTestHost.Origin);
    }

    [Theory]
    [InlineData("*")]
    [InlineData("exhibition.test")]
    [InlineData("https://exhibition.test/app")]
    [InlineData("https://exhibition.test:443")]
    [InlineData("ftp://exhibition.test")]
    public async Task EntryThatIsNoOrigin_StopsTheService(string origin)
    {
        var failure = await Should.ThrowAsync<OptionsValidationException>(async () =>
        {
            await using var host = await ExhibitionTestHost.StartAsync(origins: [origin]);
        });

        failure.Message.ShouldContain($"Exhibition:Cors:AllowedOrigins '{origin}' is not an origin");
    }

    [Theory]
    [InlineData("https://exhibition.2s.42for.net")]
    [InlineData("http://localhost:5183")]
    [InlineData("http://[::1]:5183")]
    public void Origin_AsABrowserSendsIt_IsValid(string origin)
    {
        var options = new ExhibitionCorsOptions { AllowedOrigins = [origin] };

        new ExhibitionCorsOptionsValidator().Validate(null, options).Succeeded.ShouldBeTrue();
    }
}

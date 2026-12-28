using System;
using System.Net;
using System.Net.Http;
using System.Threading.Tasks;
using _42.Platform.Cli.Authentication;
using _42.Platform.Cli.Services;
using _42.Platform.Cli.UnitTests.Authentication;
using Shouldly;
using Xunit;

namespace _42.Platform.Cli.UnitTests.Services;

// A Linux without OpenSSL, where .NET would end the process at the first request over https. The smoke test of the
// standalone builds runs sform on such a system.
[Collection(nameof(GlobalJsonSettingsCollection))]
public class OpenSslTests
{
    // What .NET throws for RSA: it found no library, or its own native library, which a
    // distribution linked to OpenSSL, does not load.
    public static TheoryData<Exception> Answers =>
    [
        new PlatformNotSupportedException(),
        new DllNotFoundException(),
        new TypeInitializationException("Interop", new DllNotFoundException()),
    ];

    [Theory]
    [MemberData(nameof(Answers))]
    public void AnExceptionOfDotNet_MeansThatItIsMissing(Exception exception)
    {
        OpenSsl.IsFound(() => throw exception).ShouldBeFalse();
    }

    [Fact]
    public void NoException_MeansThatItIsThere()
    {
        OpenSsl.IsFound(() => { }).ShouldBeTrue();
    }

    // The tests themselves run on systems that have it.
    [Fact]
    public void ThisSystem_MissesNothing()
    {
        OpenSsl.IsMissing.ShouldBeFalse();
        Should.NotThrow(OpenSsl.Require);
    }

    [Fact]
    public async Task ARequestOverHttps_IsNotSentWithoutIt()
    {
        var inner = new ScriptedHttpHandler().Respond(HttpStatusCode.OK, string.Empty);
        using var client = new HttpClient(new RequestTargetHandler(() => true) { InnerHandler = inner });

        try
        {
            var failure = await Should.ThrowAsync<AuthenticationException>(
                () => client.GetAsync("https://api.example.test/api", TestContext.Current.CancellationToken));

            failure.Reason.ShouldBe(AuthenticationFailureReason.Configuration);
            failure.Message.ShouldContain("apt-get install openssl ca-certificates");
            inner.Requests.ShouldBeEmpty();
        }
        finally
        {
            RequestTargetHandler.Reset();
        }
    }

    [Fact]
    public async Task ARequestOverHttp_NeedsNone()
    {
        var inner = new ScriptedHttpHandler().Respond(HttpStatusCode.OK, string.Empty);
        using var client = new HttpClient(new RequestTargetHandler(() => true) { InnerHandler = inner });

        try
        {
            using var response = await client.GetAsync("http://localhost:7071/api", TestContext.Current.CancellationToken);

            response.StatusCode.ShouldBe(HttpStatusCode.OK);
        }
        finally
        {
            RequestTargetHandler.Reset();
        }
    }
}

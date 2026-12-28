using System.Collections.Generic;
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
    [Theory]
    [InlineData("libssl.so.3")]
    [InlineData("libssl.so.1.1")]
    [InlineData("libssl.so.10")]
    [InlineData("libssl.so.4")]
    public void AnyVersionOfDotNet_IsFound(string library)
    {
        OpenSsl.IsFound(_ => null, name => name == library).ShouldBeTrue();
    }

    [Fact]
    public void TheVersionOfTheVariable_IsTriedFirst()
    {
        var tried = new List<string>();

        OpenSsl.IsFound(
            name => name == "DOTNET_OPENSSL_VERSION_OVERRIDE" ? "3.9" : null,
            name =>
            {
                tried.Add(name);
                return true;
            }).ShouldBeTrue();

        tried.ShouldBe(["libssl.so.3.9"]);
    }

    [Fact]
    public void NoLibrary_IsNotFound()
    {
        OpenSsl.IsFound(_ => null, _ => false).ShouldBeFalse();
        OpenSsl.IsFound(_ => string.Empty, name => name == "libssl.so.").ShouldBeFalse();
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

using System.Net;
using System.Net.Http;
using System.Threading.Tasks;
using _42.Platform.Cli.Services;
using _42.Platform.Cli.UnitTests.Authentication;
using Shouldly;
using Xunit;

namespace _42.Platform.Cli.UnitTests.Services;

// The address a failure message names: the last request of the command, never the background read of sform's own
// configuration, which runs next to it. Alone: the address is kept for the process.
[Collection(nameof(GlobalJsonSettingsCollection))]
public class RequestTargetHandlerTests
{
    [Fact]
    public async Task AnUntrackedRequest_DoesNotChangeTheAddress()
    {
        var inner = new ScriptedHttpHandler().Respond(HttpStatusCode.OK, string.Empty).Respond(HttpStatusCode.OK, string.Empty);
        using var client = new HttpClient(new RequestTargetHandler { InnerHandler = inner });

        try
        {
            await client.GetAsync("https://sign-in.example.test/token", TestContext.Current.CancellationToken);
            using var request = new HttpRequestMessage(HttpMethod.Get, "https://api.example.test/api/internal");
            request.Options.Set(RequestTargetHandler.IsUntracked, true);
            await client.SendAsync(request, TestContext.Current.CancellationToken);

            inner.Requests.Count.ShouldBe(2);
            RequestTargetHandler.LastTarget.ShouldBe("https://sign-in.example.test");
        }
        finally
        {
            RequestTargetHandler.Reset();
        }
    }
}

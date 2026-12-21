using _42.Platform.Storyteller.Api.Clients;

using Microsoft.Extensions.DependencyInjection;

namespace _42.Platform.Storyteller.Api.Functions.UnitTests.Clients;

// The rate limit of the internal endpoint: a window per client address, which the caller can't choose.
public class ClientsRateLimiterTests
{
    // The front end of Azure appends the address it saw, with its port; what stands before it comes from the caller.
    [Theory]
    [InlineData("203.0.113.7", "203.0.113.7")]
    [InlineData("203.0.113.7:51234", "203.0.113.7")]
    [InlineData("10.0.0.1, 198.51.100.9:443,203.0.113.7:51234", "203.0.113.7")]
    [InlineData("::ffff:203.0.113.7", "203.0.113.7")]
    [InlineData("[2001:db8::1]:51234", "2001:db8::1")]
    [InlineData("2001:db8::1", "2001:db8::1")]
    [InlineData("203.0.113.7, nonsense", "unknown")]
    [InlineData("", "unknown")]
    [InlineData(null, "unknown")]
    public void TheAddress_IsTheLastOneOfTheHeader(string? forwardedFor, string expected)
    {
        ClientsRateLimiter.AddressOf(Request(forwardedFor)).ShouldBe(expected);
    }

    [Fact]
    public void OverTheLimit_TheAddressWaits_AlsoWithAnotherSpoofedEntry_AndAnotherAddressDoesNot()
    {
        using var limiter = new ClientsRateLimiter();

        for (var index = 0; index < ClientsRateLimiter.PermitsPerWindow; index++)
        {
            limiter.TryAcquire(Request($"10.0.0.{index}, 203.0.113.7:51234"), out _).ShouldBeTrue();
        }

        limiter.TryAcquire(Request("10.9.9.9, 203.0.113.7:51235"), out var retryAfter).ShouldBeFalse();
        retryAfter.ShouldBeInRange(TimeSpan.FromMilliseconds(1), ClientsRateLimiter.Window);
        limiter.TryAcquire(Request("203.0.113.8:51234"), out _).ShouldBeTrue();
    }

    private static TestHttpRequestData Request(string? forwardedFor)
    {
        var headers = forwardedFor is null ? null : new Dictionary<string, string> { ["X-Forwarded-For"] = forwardedFor };
        return FunctionTestDoubles.CreateRequest(new ServiceCollection().BuildServiceProvider(), headers).Request;
    }
}

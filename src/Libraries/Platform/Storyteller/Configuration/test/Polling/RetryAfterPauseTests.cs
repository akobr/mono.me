using System.Net;
using System.Net.Http.Headers;
using _42.Platform.Storyteller.Sdk.Configuring.Polling;
using _42.Platform.Storyteller.Sdk.Configuring.Transport;
using Microsoft.Extensions.Time.Testing;

namespace _42.Platform.Storyteller.Sdk.Configuring.UnitTests.Polling;

public sealed class RetryAfterPauseTests
{
    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 26, 8, 0, 0, TimeSpan.Zero));

    [Fact]
    public void Seconds_RunDown()
    {
        var pause = new RetryAfterPause(_time);
        pause.Remaining.ShouldBe(TimeSpan.Zero);

        pause.Record(Seconds(40));

        pause.Remaining.ShouldBe(TimeSpan.FromSeconds(40));
        _time.Advance(TimeSpan.FromSeconds(25));
        pause.Remaining.ShouldBe(TimeSpan.FromSeconds(15));
        _time.Advance(TimeSpan.FromSeconds(25));
        pause.Remaining.ShouldBe(TimeSpan.Zero);
    }

    [Fact]
    public void ADate_CountsFromNow()
    {
        var pause = new RetryAfterPause(_time);

        pause.Record(new RetryConditionHeaderValue(_time.GetUtcNow().AddSeconds(40)));

        pause.Remaining.ShouldBe(TimeSpan.FromSeconds(40));
    }

    [Fact]
    public void NoHeader_AZero_AndADateInThePast_AreNoPause()
    {
        var pause = new RetryAfterPause(_time);

        pause.Record(null);
        pause.Record(Seconds(0));
        pause.Record(new RetryConditionHeaderValue(_time.GetUtcNow().AddSeconds(-40)));

        pause.Remaining.ShouldBe(TimeSpan.Zero);
    }

    [Fact]
    public void TheLatestEnd_Counts()
    {
        var pause = new RetryAfterPause(_time);
        pause.Record(Seconds(40));

        pause.Record(Seconds(10));
        pause.Remaining.ShouldBe(TimeSpan.FromSeconds(40));

        _time.Advance(TimeSpan.FromSeconds(35));
        pause.Record(Seconds(10));
        pause.Remaining.ShouldBe(TimeSpan.FromSeconds(10));
    }

    [Theory]
    [InlineData(HttpStatusCode.TooManyRequests, 40)]
    [InlineData(HttpStatusCode.ServiceUnavailable, 40)]
    [InlineData(HttpStatusCode.OK, 0)]
    [InlineData(HttpStatusCode.NotModified, 0)]
    public async Task TheHandler_NotesTheHeaderOfAnError(HttpStatusCode status, int seconds)
    {
        var pause = new RetryAfterPause(_time);
        using var primary = new StubHttpHandler();
        primary.Respond(status, null, ("Retry-After", "40"));
        using var invoker = new HttpMessageInvoker(new RetryAfterHandler(pause, primary));
        using var request = new HttpRequestMessage(HttpMethod.Get, TestDocuments.Endpoint);

        using var response = await invoker.SendAsync(request, TestContext.Current.CancellationToken);

        response.StatusCode.ShouldBe(status);
        pause.Remaining.ShouldBe(TimeSpan.FromSeconds(seconds));
    }

    private static RetryConditionHeaderValue Seconds(int seconds)
    {
        return new RetryConditionHeaderValue(TimeSpan.FromSeconds(seconds));
    }
}

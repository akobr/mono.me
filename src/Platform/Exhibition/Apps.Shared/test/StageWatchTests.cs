using System.Diagnostics;
using System.Net;

using _42.Platform.Exhibition.Apps.Shared.UnitTests.Sample;
using _42.Platform.Exhibition.Apps.Shared.UnitTests.Support;

using Microsoft.Extensions.DependencyInjection;

namespace _42.Platform.Exhibition.Apps.Shared.UnitTests;

// Whether the stage is live: the Director's "live", asked in the background at most once in five seconds, with two
// seconds for an answer and one try.
public class StageWatchTests
{
    [Fact]
    public async Task WithoutTheDirectorsAddress_TheStageIsNotLive_AndNobodyIsAsked()
    {
        await using var host = await SampleHost.StartAsync();
        var watch = Watch(host);

        watch.IsLive.ShouldBeFalse();
        await watch.Asking;

        watch.IsLive.ShouldBeFalse();
        host.Director.Calls.ShouldBe(0);
    }

    [Fact]
    public async Task AlwaysLive_IsLive_AndNobodyIsAsked()
    {
        await using var host = await SampleHost.StartAsync(configure: options =>
        {
            options.Director = true;
            options.Settings["Exhibition:Refresh:AlwaysLive"] = "true";
        });
        var watch = Watch(host);

        watch.IsLive.ShouldBeTrue();
        await watch.Asking;

        host.Director.Calls.ShouldBe(0);
    }

    [Fact]
    public async Task TheFirstRequest_DoesNotWaitForTheDirector_AndTheNextOneKnows()
    {
        await using var host = await WithDirectorAsync();
        host.Director.Live = true;
        host.Director.Hold();
        var watch = Watch(host);

        // Nothing is known yet, so the stage is not live; the question is on its way, and nobody waits for it.
        watch.IsLive.ShouldBeFalse();
        watch.IsLive.ShouldBeFalse();
        watch.Asking.IsCompleted.ShouldBeFalse();

        host.Director.Release();
        await watch.Asking;

        watch.IsLive.ShouldBeTrue();
        host.Director.Calls.ShouldBe(1);
        host.Director.LastAddress.ShouldBe(new Uri("http://director.test/api/stage"));
    }

    [Fact]
    public async Task TheDirector_IsAskedAtMostOnceInFiveSeconds()
    {
        await using var host = await WithDirectorAsync();
        var watch = Watch(host);

        for (var index = 0; index < 20; index++)
        {
            _ = watch.IsLive;
            await watch.Asking;
        }

        host.Director.Calls.ShouldBe(1);

        host.Advance(StageWatch.AskInterval - TimeSpan.FromMilliseconds(1));
        _ = watch.IsLive;
        await watch.Asking;
        host.Director.Calls.ShouldBe(1);

        host.Advance(TimeSpan.FromMilliseconds(1));
        _ = watch.IsLive;
        await watch.Asking;
        host.Director.Calls.ShouldBe(2);
    }

    [Fact]
    public async Task TheStage_FollowsTheDirector_OneQuestionLater()
    {
        await using var host = await WithDirectorAsync();
        var watch = Watch(host);

        host.Director.Live = true;
        (await AskAsync(host, watch)).ShouldBeTrue();

        host.Director.Live = false;
        (await AskAsync(host, watch)).ShouldBeFalse();
    }

    [Theory]
    [InlineData("""{"live":true}""", true)]
    [InlineData("""{"state":"Free","live":true,"run":null}""", true)]
    [InlineData("""{"live":false}""", false)]
    [InlineData("""{"live":"true"}""", false)]
    [InlineData("""{"live":1}""", false)]
    [InlineData("""{"live":null}""", false)]
    [InlineData("""{"Live":true}""", false)]
    [InlineData("""{"state":"Busy","run":{"live":true}}""", false)]
    [InlineData("""[true]""", false)]
    [InlineData("true", false)]
    [InlineData("the stage is live, trust me", false)]
    [InlineData("", false)]
    public async Task OnlyTheMemberLive_AndOnlyTrue_MakesTheStageLive(string body, bool expected)
    {
        await using var host = await WithDirectorAsync();
        host.Director.Body = body;

        (await AskAsync(host, Watch(host))).ShouldBe(expected);
    }

    [Theory]
    [InlineData(HttpStatusCode.InternalServerError)]
    [InlineData(HttpStatusCode.ServiceUnavailable)]
    [InlineData(HttpStatusCode.TooManyRequests)]
    [InlineData(HttpStatusCode.NotFound)]
    public async Task ADirectorThatFails_IsAskedOnce_AndTheStageIsNotLive(HttpStatusCode status)
    {
        await using var host = await WithDirectorAsync();
        var watch = Watch(host);

        host.Director.Live = true;
        (await AskAsync(host, watch)).ShouldBeTrue();

        // The answer says live, but it is no answer of a working Director. The retries of the service defaults would
        // send it again, or wait for their first delay until the two seconds are over: one try ends at once.
        host.Director.Status = status;
        var started = Stopwatch.StartNew();
        (await AskAsync(host, watch)).ShouldBeFalse();

        started.Elapsed.ShouldBeLessThan(TimeSpan.FromSeconds(1.5));
        host.Director.Calls.ShouldBe(2);
    }

    [Fact]
    public async Task ADirectorThatSleeps_IsAskedOnce_AndTheStageIsNotLive()
    {
        await using var host = await WithDirectorAsync();
        var watch = Watch(host);

        host.Director.Live = true;
        (await AskAsync(host, watch)).ShouldBeTrue();

        host.Director.IsDown = true;
        var started = Stopwatch.StartNew();
        (await AskAsync(host, watch)).ShouldBeFalse();

        started.Elapsed.ShouldBeLessThan(TimeSpan.FromSeconds(1.5));
        host.Director.Calls.ShouldBe(2);
    }

    // Real time: the timeout is the HttpClient's.
    [Fact]
    public async Task ADirectorSlowerThanTwoSeconds_IsGivenUp_AndTheStageIsNotLive()
    {
        await using var host = await WithDirectorAsync();
        var watch = Watch(host);
        host.Director.Live = true;
        host.Director.Delay = TimeSpan.FromSeconds(30);

        var started = Stopwatch.StartNew();
        watch.IsLive.ShouldBeFalse();
        await watch.Asking;

        started.Elapsed.ShouldBeLessThan(TimeSpan.FromSeconds(15));
        started.Elapsed.ShouldBeGreaterThan(StageWatch.AskTimeout - TimeSpan.FromMilliseconds(200));
        watch.IsLive.ShouldBeFalse();
        host.Director.Calls.ShouldBe(1);
    }

    [Fact]
    public async Task TheTenants_SayWhetherTheStageIsLive()
    {
        await using var host = await WithDirectorAsync();
        host.Director.Live = true;
        host.Director.Hold();

        // The request is answered while the Director has not said anything yet.
        (await host.GetAsync("/api/tenants")).Json.GetProperty("live").GetBoolean().ShouldBeFalse();
        host.Director.Release();
        await Watch(host).Asking;

        (await host.GetAsync("/api/tenants")).Json.GetProperty("live").GetBoolean().ShouldBeTrue();
        (await host.GetAsync("/api/app")).Json.GetProperty("refresh").GetProperty("live").GetBoolean().ShouldBeTrue();
    }

    [Theory]
    [InlineData("https://director.example", "https://director.example/api/stage")]
    [InlineData("https://director.example/", "https://director.example/api/stage")]
    [InlineData("http://localhost:5360", "http://localhost:5360/api/stage")]
    [InlineData(" https://director.example/base/ ", "https://director.example/base/api/stage")]
    public void TheStage_IsApiStageBelowTheDirectorsAddress(string url, string expected)
    {
        StageWatch.TryGetStageAddress(url, out var address).ShouldBeTrue();
        address.ShouldBe(new Uri(expected));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("director")]
    [InlineData("/api/stage")]
    [InlineData("ftp://director.example")]
    [InlineData("https://director.example?run=1")]
    [InlineData("https://director.example#stage")]
    public void WhatIsNoHttpAddress_IsNoDirector(string? url)
    {
        StageWatch.TryGetStageAddress(url, out _).ShouldBeFalse();
    }

    private static Task<ExhibitionAppHost> WithDirectorAsync()
    {
        return SampleHost.StartAsync(configure: options => options.Director = true);
    }

    private static StageWatch Watch(ExhibitionAppHost host)
    {
        return host.Services.GetRequiredService<StageWatch>();
    }

    // The next question to the Director and what the stage is after its answer.
    private static async Task<bool> AskAsync(ExhibitionAppHost host, StageWatch watch)
    {
        host.Advance(StageWatch.AskInterval);
        _ = watch.IsLive;
        await watch.Asking;
        return watch.IsLive;
    }
}

using System.Net;

using _42.Platform.Exhibition.Apps.Shared.UnitTests.Sample;
using _42.Platform.Exhibition.Apps.Shared.UnitTests.Support;
using _42.Platform.Storyteller.Sdk.Configuring;

using Microsoft.Extensions.Logging;

namespace _42.Platform.Exhibition.Apps.Shared.UnitTests;

// A platform that breaks: its answer has an exception text and a stack trace, which the library puts into the message
// of its own exception. Nothing of it reaches a caller, with or without a snapshot to fall back on. All of it is in
// the log.
public class PlatformFailureTests
{
    private static readonly string[] Secrets =
    [
        "anvil fell",
        "connection string",
        "InvalidOperationException",
        "SecretSauce",
        "line 42",
        "fuse box",
        "third basement",
        "InternalError",
        "127.0.0.1",
        "   at ",
    ];

    [Fact]
    public async Task WithoutASnapshot_NoAnswerHoldsThePlatformsWords()
    {
        await using var host = await SampleHost.StartAsync();
        host.Platform.FailEverything();

        var answers = await AskEverythingAsync(host);

        answers.Select(answer => answer.Status).ShouldBe(
        [
            HttpStatusCode.OK,
            HttpStatusCode.ServiceUnavailable,
            HttpStatusCode.ServiceUnavailable,
            HttpStatusCode.ServiceUnavailable,
            HttpStatusCode.ServiceUnavailable,
        ]);

        foreach (var answer in answers.Skip(1))
        {
            answer.IsProblem.ShouldBeTrue();
            answer.Text.ShouldBe(
                $$"""{"type":"about:blank","title":"Service Unavailable","status":503,"code":"PlatformUnavailable","detail":"{{PlatformFailure.Unavailable.Message}}"}""");
        }

        ShouldHoldNoSecret(answers);
        ShouldBeInTheLog(host);
    }

    [Fact]
    public async Task WithAStaleSnapshot_NoAnswerHoldsThePlatformsWords()
    {
        await using var host = await SampleHost.StartAsync();
        await AskEverythingAsync(host);

        host.Platform.FailEverything();
        host.Advance(ExhibitionAppHost.PastIdle);
        var answers = await AskEverythingAsync(host);

        // Everything is answered from what the application read before.
        answers.ShouldAllBe(answer => answer.Status == HttpStatusCode.OK);
        answers[2].Json.GetProperty("tenants").EnumerateArray().ShouldAllBe(tenant =>
            tenant.GetProperty("read").GetProperty("stale").GetBoolean()
            && tenant.GetProperty("read").GetProperty("error").GetProperty("message").GetString() == PlatformFailure.Unavailable.Message);
        answers[3].Json.GetProperty("stale").GetBoolean().ShouldBeTrue();
        answers[4].Json.GetProperty("outcome").GetString().ShouldBe("Done");

        ShouldHoldNoSecret(answers);
        ShouldBeInTheLog(host);
    }

    // The tenants are known, and only their configurations fail: the answer is 200 with an error per tenant.
    [Fact]
    public async Task InTheErrorOfATenant_ThereIsACodeAndAFixedText()
    {
        await using var host = await SampleHost.StartAsync();
        host.Platform.Fail(500, "InternalError", (route, _) => route == FakeStoryteller.ResolvedRoute);

        var answers = await AskEverythingAsync(host);

        answers[2].Status.ShouldBe(HttpStatusCode.OK);
        answers[2].Json.GetProperty("tenants").EnumerateArray().ShouldAllBe(tenant =>
            !JsonValues.Has(tenant, "settings")
            && tenant.GetProperty("read").GetProperty("error").GetRawText() == $$"""{"code":"PlatformUnavailable","message":"{{PlatformFailure.Unavailable.Message}}"}""");

        ShouldHoldNoSecret(answers);
        ShouldBeInTheLog(host);
    }

    // The library's exception names the key, the status, the platform's message and its hint. Only its status counts.
    [Fact]
    public void AFailure_IsACodeAndAFixedText_WhateverTheExceptionSays()
    {
        const string words = "Reading @fourth-wall.toons-and-tyrants.stage.exe.acme.crm.rocket-skates failed (500 InternalError): the anvil fell on the connection string.";

        PlatformFailure.Of(new StorytellerConfigurationException(words, "key", 500, "InternalError", true)).ShouldBe(PlatformFailure.Unavailable);
        PlatformFailure.Of(new StorytellerConfigurationException(words, "key", null, null, true)).ShouldBe(PlatformFailure.Unavailable);
        PlatformFailure.Of(new StorytellerConfigurationException(words, "key", 401, null, false)).ShouldBe(PlatformFailure.Refused);
        PlatformFailure.Of(new StorytellerConfigurationException(words, "key", 403, "AnnotationRestricted", false)).ShouldBe(PlatformFailure.Refused);
        PlatformFailure.Of(new StorytellerConfigurationException(words, "key", 404, null, false)).ShouldBe(PlatformFailure.NotFound);
        PlatformFailure.Of(new StorytellerConfigurationException(words, "key", 422, "binding.evaluation", false)).ShouldBe(PlatformFailure.Unresolved);
        PlatformFailure.Of(new InvalidOperationException(words)).ShouldBe(PlatformFailure.Unavailable);
        PlatformFailure.Of(new HttpRequestException(words)).ShouldBe(PlatformFailure.Unavailable);

        new[] { PlatformFailure.Unavailable, PlatformFailure.NotSetUp, PlatformFailure.Refused, PlatformFailure.NotFound, PlatformFailure.Unresolved }
            .ShouldAllBe(failure => !failure.Message.Contains("anvil", StringComparison.Ordinal) && failure.Message.EndsWith('.'));
    }

    // GET /, the application, the tenants, a configuration and an action: every kind of answer.
    private static async Task<IReadOnlyList<HostAnswer>> AskEverythingAsync(ExhibitionAppHost host)
    {
        return
        [
            await host.GetAsync("/"),
            await host.GetAsync("/api/app"),
            await host.GetAsync("/api/tenants", Guid.NewGuid()),
            await host.GetAsync($"/api/tenants/{SampleHost.RocketSkates}/configuration"),
            await host.PostAsync($"/api/tenants/{SampleHost.RocketSkates}/things", new { thing = SampleApp.Anvil }, Guid.NewGuid()),
        ];
    }

    private static void ShouldHoldNoSecret(IReadOnlyList<HostAnswer> answers)
    {
        foreach (var answer in answers)
        {
            foreach (var secret in Secrets)
            {
                answer.Text.ShouldNotContain(secret);
            }
        }
    }

    // The exception with the platform's body went to the log, as a warning of the application.
    private static void ShouldBeInTheLog(ExhibitionAppHost host)
    {
        var warnings = host.Logs.Of(LogLevel.Warning, "_42.Platform.Exhibition.Apps.Shared");

        warnings.ShouldNotBeEmpty();
        warnings.ShouldContain(line => line.Text.Contains(FakeStoryteller.FailureText, StringComparison.Ordinal));
        warnings.ShouldContain(line => line.Text.Contains("SecretSauce", StringComparison.Ordinal));
    }
}

using System.Text.Json.Nodes;
using _42.Testing.UI.Automation.Review.Anthropic.UnitTests.Fakes;
using Microsoft.Extensions.Configuration;

namespace _42.Testing.UI.Automation.Review.Anthropic.UnitTests;

public sealed class AnthropicRecordingReviewerTests
{
    private const string Answer = """
        {"summary":"Step 1 is backed; step 2 never checks the URL.","steps":[
          {"number":1,"verdict":"covered","evidence":["dialog \"Filters\" is visible"],"gaps":[]},
          {"number":2,"verdict":"uncovered","evidence":[],"gaps":["Nothing checks that the URL gets q=type:sbt"]}]}
        """;

    [Fact]
    public async Task Review_SendsTheCachedInstructions_TheBrief_TheSchema_AndFallbacks()
    {
        var claude = new FakeClaude { Answer = Answer };
        var reviewer = new AnthropicRecordingReviewer(new AnthropicReviewOptions { ApiKey = "sk-test", Effort = "medium" }, new HttpClient(claude));

        await reviewer.ReviewAsync(Requests.Page(), TestContext.Current.CancellationToken);

        var (request, body) = claude.Requests.ShouldHaveSingleItem();
        request.RequestUri!.AbsolutePath.ShouldBe("/v1/messages");
        var headers = string.Join(";", request.Headers.Select(header => $"{header.Key}={string.Join(",", header.Value)}"));
        headers.ShouldContain("sk-test", customMessage: "the API key of the settings authenticates the call");
        headers.ShouldContain("server-side-fallback-2026-07-01");

        body["model"]!.GetValue<string>().ShouldBe("claude-sonnet-5-5");
        body["max_tokens"]!.GetValue<int>().ShouldBe(16_000);
        body["fallbacks"]!.GetValue<string>().ShouldBe("default");
        body["thinking"]!["type"]!.GetValue<string>().ShouldBe("adaptive");
        body["output_config"]!["effort"]!.GetValue<string>().ShouldBe("medium");
        body["output_config"]!["format"]!["type"]!.GetValue<string>().ShouldBe("json_schema");
        body["output_config"]!["format"]!["schema"]!["required"]!.AsArray().Select(item => item!.GetValue<string>()).ShouldBe(["summary", "steps"]);

        var system = body["system"]!.AsArray().ShouldHaveSingleItem()!;
        system["text"]!.GetValue<string>().ShouldBe(ReviewPrompt.System);
        system["cache_control"]!["type"]!.GetValue<string>().ShouldBe("ephemeral");

        var message = body["messages"]!.AsArray().ShouldHaveSingleItem()!;
        message["role"]!.GetValue<string>().ShouldBe("user");
        message["content"]!.GetValue<string>().ShouldBe(ReviewPrompt.Brief(Requests.Page()));
    }

    [Fact]
    public async Task Review_ReturnsTheParsedAnswer_WithTheUsage()
    {
        var reviewer = new AnthropicRecordingReviewer(new AnthropicReviewOptions { ApiKey = "sk-test" }, new HttpClient(new FakeClaude { Answer = Answer }));

        var review = await reviewer.ReviewAsync(Requests.Page(), TestContext.Current.CancellationToken);

        reviewer.Name.ShouldBe("Anthropic");
        reviewer.Model.ShouldBe("claude-sonnet-5-5");
        review.Summary.ShouldBe("Step 1 is backed; step 2 never checks the URL.");
        review.Steps.Select(step => (step.Number, step.Verdict)).ShouldBe([(1, StepVerdict.Covered), (2, StepVerdict.Uncovered)]);
        review.Usage.ShouldBe(new ReviewUsage(1800, 640, 1100, 0));
    }

    [Theory]
    [InlineData("refusal", "declined to review")]
    [InlineData("max_tokens", "cut off at MaxTokens")]
    public async Task Review_ThatTheModelDidNotFinish_Throws(string stopReason, string message)
    {
        var reviewer = new AnthropicRecordingReviewer(new AnthropicReviewOptions { ApiKey = "sk-test" }, new HttpClient(new FakeClaude { Answer = Answer, StopReason = stopReason }));

        var exception = await Should.ThrowAsync<RecordingReviewException>(() => reviewer.ReviewAsync(Requests.Page(), TestContext.Current.CancellationToken));

        exception.Message.ShouldContain(message);
        exception.Usage.ShouldBe(new ReviewUsage(1800, 640, 1100, 0));
    }

    [Fact]
    public async Task Review_AnsweredByAFallback_NamesItsModel_AndCountsEveryAttempt()
    {
        var claude = new FakeClaude
        {
            Answer = Answer,
            Model = "claude-sonnet-5",
            Iterations =
            [
                new JsonObject { ["type"] = "message", ["model"] = "claude-sonnet-5-5", ["input_tokens"] = 1800, ["output_tokens"] = 40, ["cache_read_input_tokens"] = 1100, ["cache_creation_input_tokens"] = 0 },
                new JsonObject { ["type"] = "fallback_message", ["model"] = "claude-sonnet-5", ["input_tokens"] = 2900, ["output_tokens"] = 600, ["cache_read_input_tokens"] = 0, ["cache_creation_input_tokens"] = 0 },
            ],
        };
        var reviewer = new AnthropicRecordingReviewer(new AnthropicReviewOptions { ApiKey = "sk-test" }, new HttpClient(claude));

        var review = await reviewer.ReviewAsync(Requests.Page(), TestContext.Current.CancellationToken);

        review.Model.ShouldBe("claude-sonnet-5");
        review.Usage.ShouldBe(new ReviewUsage(4700, 640, 1100, 0));
    }

    [Fact]
    public async Task Review_AnsweredByTheRequestedModel_NamesNoOther()
    {
        var reviewer = new AnthropicRecordingReviewer(new AnthropicReviewOptions { ApiKey = "sk-test" }, new HttpClient(new FakeClaude { Answer = Answer }));

        (await reviewer.ReviewAsync(Requests.Page(), TestContext.Current.CancellationToken)).Model.ShouldBeNull();
    }

    [Fact]
    public async Task Review_WhoseAnswerDoesNotParse_Throws_WithTheUsage()
    {
        var reviewer = new AnthropicRecordingReviewer(new AnthropicReviewOptions { ApiKey = "sk-test" }, new HttpClient(new FakeClaude { Answer = "not json" }));

        var exception = await Should.ThrowAsync<RecordingReviewException>(() => reviewer.ReviewAsync(Requests.Page(), TestContext.Current.CancellationToken));

        exception.Message.ShouldBe("The review is not JSON.");
        exception.Usage.ShouldBe(new ReviewUsage(1800, 640, 1100, 0));
    }

    [Fact]
    public void Provider_CreatesTheReviewerOfItsSection()
    {
        var section = Section(new() { ["Recording:Review:Anthropic:ApiKey"] = "sk-test", ["Recording:Review:Anthropic:Model"] = "claude-opus-5-5" });

        var reviewer = new AnthropicRecordingReviewerProvider().CreateReviewer(EmptyServices.Instance, section);

        reviewer.Model.ShouldBe("claude-opus-5-5");
    }

    [Fact]
    public void Provider_WithoutAKeyOrWithAWrongEffort_NamesTheSettings()
    {
        var section = Section(new() { ["Recording:Review:Anthropic:Effort"] = "huge" });

        var exception = Should.Throw<InvalidOperationException>(() => new AnthropicRecordingReviewerProvider().CreateReviewer(EmptyServices.Instance, section));

        exception.Message.ShouldContain("Recording:Review:Anthropic:ApiKey is not set");
        exception.Message.ShouldContain("UITESTS_Recording__Review__Anthropic__ApiKey");
        exception.Message.ShouldContain("Recording:Review:Anthropic:Effort must be one of low, medium, high, xhigh, max");
    }

    private static IConfigurationSection Section(Dictionary<string, string?> values)
    {
        return new ConfigurationBuilder().AddInMemoryCollection(values).Build().GetSection("Recording:Review:Anthropic");
    }

    private sealed class EmptyServices : IServiceProvider
    {
        public static EmptyServices Instance { get; } = new();

        public object? GetService(Type serviceType)
        {
            return null;
        }
    }
}

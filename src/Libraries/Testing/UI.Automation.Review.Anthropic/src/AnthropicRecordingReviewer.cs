using Anthropic;
using Anthropic.Models.Beta;
using Anthropic.Models.Beta.Messages;

namespace _42.Testing.UI.Automation.Review.Anthropic;

// Reviews a recording with Claude through the Messages API: one call per case, the reviewer's instructions as a cached
// system prompt (ReviewPrompt.System), the case and the recording as the message (ReviewPrompt.Brief), the answer as
// JSON of ReviewPrompt.Schema (structured outputs), adaptive thinking at the configured effort, and server-side
// fallbacks: a policy decline is answered by a fallback model in the same call. A decline that remains, an answer cut
// off by MaxTokens or one that does not parse is a RecordingReviewException.
public sealed class AnthropicRecordingReviewer : IRecordingReviewer
{
    public const string ReviewerName = "Anthropic";

    private readonly AnthropicReviewOptions options;
    private readonly IAnthropicClient client;

    public AnthropicRecordingReviewer(AnthropicReviewOptions options, HttpClient? httpClient = null)
    {
        ArgumentNullException.ThrowIfNull(options);

        this.options = options;
        IAnthropicClient created = new AnthropicClient
        {
            ApiKey = options.ApiKey,
            MaxRetries = options.MaxRetries,
            Timeout = TimeSpan.FromSeconds(options.TimeoutSeconds),
        };

        if (httpClient is not null)
        {
            created = created.WithOptions(current => current with { HttpClient = httpClient });
        }

        if (options.BaseUrl is { } baseUrl)
        {
            created = created.WithOptions(current => current with { BaseUrl = baseUrl.AbsoluteUri.TrimEnd('/') });
        }

        client = created;
    }

    public string Name => ReviewerName;

    public string Model => options.Model;

    public async Task<RecordingReview> ReviewAsync(RecordingReviewRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        var message = await client.Beta.Messages.Create(CreateParams(request), cancellationToken);
        var spent = UsageOf(message.Usage);
        var stop = message.StopReason?.Raw();
        if (string.Equals(stop, "refusal", StringComparison.Ordinal))
        {
            throw new RecordingReviewException($"{Model} declined to review the recording{(message.StopDetails is { } details ? $" ({details.Category}: {details.Explanation})" : string.Empty)}.", spent);
        }

        if (string.Equals(stop, "max_tokens", StringComparison.Ordinal))
        {
            throw new RecordingReviewException($"The answer of {Model} was cut off at MaxTokens ({options.MaxTokens}); raise Recording:Review:Anthropic:MaxTokens or lower Effort.", spent);
        }

        var text = string.Concat(message.Content.Select(block => block.Value).OfType<BetaTextBlock>().Select(block => block.Text));
        try
        {
            var answered = message.Model.Raw();
            return ReviewPrompt.Parse(text, request.Case) with { Usage = spent, Model = string.Equals(answered, Model, StringComparison.Ordinal) ? null : answered };
        }
        catch (RecordingReviewException exception)
        {
            throw new RecordingReviewException(exception.Message, spent, exception.InnerException);
        }
    }

    // The tokens of the call: with server-side fallbacks every attempt is an iteration and each is billed, so the
    // iterations' sum when there are any; the top-level usage (the answering attempt) otherwise.
    internal static ReviewUsage UsageOf(BetaUsage usage)
    {
        if (usage.Iterations is { Count: > 0 } iterations)
        {
            var parts = iterations.Select(iteration => iteration.Match(
                message => (message.InputTokens, message.OutputTokens, message.CacheReadInputTokens, message.CacheCreationInputTokens),
                compaction => (compaction.InputTokens, compaction.OutputTokens, compaction.CacheReadInputTokens, compaction.CacheCreationInputTokens),
                advisor => (advisor.InputTokens, advisor.OutputTokens, advisor.CacheReadInputTokens, advisor.CacheCreationInputTokens),
                fallback => (fallback.InputTokens, fallback.OutputTokens, fallback.CacheReadInputTokens, fallback.CacheCreationInputTokens))).ToList();
            return new ReviewUsage(
                parts.Sum(part => part.InputTokens),
                parts.Sum(part => part.OutputTokens),
                parts.Sum(part => part.CacheReadInputTokens),
                parts.Sum(part => part.CacheCreationInputTokens));
        }

        return new ReviewUsage(usage.InputTokens, usage.OutputTokens, usage.CacheReadInputTokens ?? 0, usage.CacheCreationInputTokens ?? 0);
    }

    internal MessageCreateParams CreateParams(RecordingReviewRequest request)
    {
        return new MessageCreateParams
        {
            Model = options.Model,
            MaxTokens = options.MaxTokens,
            Betas = [AnthropicBeta.ServerSideFallback2026_07_01],
            Fallbacks = new Default(),
            System = new List<BetaTextBlockParam>
            {
                new() { Text = ReviewPrompt.System, CacheControl = new BetaCacheControlEphemeral() },
            },
            Messages = [new BetaUserMessageParam { Content = ReviewPrompt.Brief(request) }],
            Thinking = new BetaThinkingConfigAdaptive(),
            OutputConfig = new BetaOutputConfig
            {
                Effort = EffortOf(options.Effort),
                Format = new BetaJsonOutputFormat { Schema = ReviewPrompt.Schema },
            },
        };
    }

    private static Effort EffortOf(string effort)
    {
        return effort.Trim().ToLowerInvariant() switch
        {
            "low" => global::Anthropic.Models.Beta.Messages.Effort.Low,
            "medium" => global::Anthropic.Models.Beta.Messages.Effort.Medium,
            "xhigh" => global::Anthropic.Models.Beta.Messages.Effort.Xhigh,
            "max" => global::Anthropic.Models.Beta.Messages.Effort.Max,
            _ => global::Anthropic.Models.Beta.Messages.Effort.High,
        };
    }
}

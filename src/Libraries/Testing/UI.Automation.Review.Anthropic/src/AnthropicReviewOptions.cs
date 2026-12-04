namespace _42.Testing.UI.Automation.Review.Anthropic;

// The section Recording:Review:Anthropic: the Claude API key (user secrets, or UITESTS_Recording__Review__Anthropic__ApiKey),
// the model, how hard it thinks (Effort: low, medium, high, xhigh or max), the cap of its answer with its thinking, the
// time one call may take (retries not included), the SDK's retries of rate limits, overloads and connection errors,
// and another endpoint (a proxy) when set.
public sealed class AnthropicReviewOptions
{
    public const string DefaultModel = "claude-sonnet-5-5";

    private static readonly string[] Efforts = ["low", "medium", "high", "xhigh", "max"];

    public string? ApiKey { get; set; }

    public string Model { get; set; } = DefaultModel;

    public string Effort { get; set; } = "high";

    public int MaxTokens { get; set; } = 16_000;

    public int TimeoutSeconds { get; set; } = 180;

    public int MaxRetries { get; set; } = 2;

    public Uri? BaseUrl { get; set; }

    // The problems of the settings, each naming its key under the given section path.
    public IReadOnlyList<string> Validate(string sectionPath)
    {
        var errors = new List<string>();
        if (string.IsNullOrWhiteSpace(ApiKey))
        {
            errors.Add($"{sectionPath}:ApiKey is not set (the Claude API key: the user secrets, or UITESTS_{sectionPath.Replace(":", "__", StringComparison.Ordinal)}__ApiKey).");
        }

        if (string.IsNullOrWhiteSpace(Model))
        {
            errors.Add($"{sectionPath}:Model is empty.");
        }

        if (!Efforts.Contains(Effort?.Trim().ToLowerInvariant()))
        {
            errors.Add($"{sectionPath}:Effort must be one of {string.Join(", ", Efforts)}; it is '{Effort}'.");
        }

        if (MaxTokens is < 1_024 or > 128_000)
        {
            errors.Add($"{sectionPath}:MaxTokens must be between 1024 and 128000.");
        }

        if (TimeoutSeconds < 10)
        {
            errors.Add($"{sectionPath}:TimeoutSeconds must be at least 10.");
        }

        if (MaxRetries is < 0 or > 10)
        {
            errors.Add($"{sectionPath}:MaxRetries must be between 0 and 10.");
        }

        return errors;
    }
}

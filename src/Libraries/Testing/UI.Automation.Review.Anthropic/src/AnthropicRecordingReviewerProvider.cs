using Microsoft.Extensions.Configuration;

namespace _42.Testing.UI.Automation.Review.Anthropic;

// The Claude reviewer of recordings, configured in Recording:Review:Anthropic (AnthropicReviewOptions). List it in the
// setup's RecordingReviewerProviders. HttpClient: for tests, or a proxy's handler; the SDK's own when null.
public sealed class AnthropicRecordingReviewerProvider(HttpClient? httpClient = null) : IRecordingReviewerProvider
{
    public string Name => AnthropicRecordingReviewer.ReviewerName;

    public IRecordingReviewer CreateReviewer(IServiceProvider services, IConfiguration section)
    {
        ArgumentNullException.ThrowIfNull(section);

        var options = new AnthropicReviewOptions();
        section.Bind(options);
        var path = section is IConfigurationSection named ? named.Path : $"Recording:Review:{Name}";
        var errors = options.Validate(path);
        if (errors.Count > 0)
        {
            throw new InvalidOperationException(string.Join(" ", errors));
        }

        return new AnthropicRecordingReviewer(options, httpClient);
    }
}

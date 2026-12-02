using Microsoft.Extensions.Options;

namespace _42.Platform.Exhibition.Shared;

// A window without a permit is not a limit: the limiter refuses to make one, at the first request and for every
// request. So the service refuses to start with it.
public sealed class ExhibitionRateLimitOptionsValidator : IValidateOptions<ExhibitionRateLimitOptions>
{
    public ValidateOptionsResult Validate(string? name, ExhibitionRateLimitOptions options)
    {
        var failures = new List<string>();

        if (options.ReadsPerMinute < 1)
        {
            failures.Add($"{ExhibitionRateLimitOptions.SectionName}:ReadsPerMinute must be at least 1.");
        }

        if (options.ActionsPerMinute < 1)
        {
            failures.Add($"{ExhibitionRateLimitOptions.SectionName}:ActionsPerMinute must be at least 1.");
        }

        return failures.Count == 0 ? ValidateOptionsResult.Success : ValidateOptionsResult.Fail(failures);
    }
}

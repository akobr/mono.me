using Microsoft.Extensions.Options;

namespace _42.Platform.Exhibition.Director.Hosting;

internal sealed class DirectorLimitOptionsValidator : IValidateOptions<DirectorLimitOptions>
{
    public ValidateOptionsResult Validate(string? name, DirectorLimitOptions options)
    {
        var failures = new List<string>();

        if (options.SecondsBetweenStarts < 0)
        {
            failures.Add($"{DirectorLimitOptions.SectionName}:{nameof(options.SecondsBetweenStarts)} must not be negative.");
        }

        Check(options.RunsPerVisitorPerHour, nameof(options.RunsPerVisitorPerHour), failures);
        Check(options.RunsPerScenarioPerDay, nameof(options.RunsPerScenarioPerDay), failures);
        Check(options.RunsPerDay, nameof(options.RunsPerDay), failures);

        return failures.Count > 0 ? ValidateOptionsResult.Fail(failures) : ValidateOptionsResult.Success;
    }

    private static void Check(int value, string member, List<string> failures)
    {
        if (value < 1)
        {
            failures.Add($"{DirectorLimitOptions.SectionName}:{member} must be at least 1.");
        }
    }
}

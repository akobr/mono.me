using Microsoft.Extensions.Options;

namespace _42.Platform.Exhibition.Apps.Shared;

// An interval below a second would turn every request into a read of the platform, and "3" is three days to a
// TimeSpan. Both stop the service at its start. The wait budget has the same bounds: a read of a healthy platform
// needs its moment, and "3" would be three days of patience.
internal sealed class ExhibitionRefreshOptionsValidator : IValidateOptions<ExhibitionRefreshOptions>
{
    private static readonly TimeSpan Shortest = TimeSpan.FromSeconds(1);
    private static readonly TimeSpan Longest = TimeSpan.FromHours(1);

    public ValidateOptionsResult Validate(string? name, ExhibitionRefreshOptions options)
    {
        var failures = new List<string>();

        Check(failures, "Live:Configuration", options.Live?.Configuration);
        Check(failures, "Live:Tenants", options.Live?.Tenants);
        Check(failures, "Idle:Configuration", options.Idle?.Configuration);
        Check(failures, "Idle:Tenants", options.Idle?.Tenants);
        Check(failures, nameof(options.WaitBudget), options.WaitBudget);

        return failures.Count == 0 ? ValidateOptionsResult.Success : ValidateOptionsResult.Fail(failures);
    }

    private static void Check(List<string> failures, string name, TimeSpan? time)
    {
        if (time is not { } value || value < Shortest || value > Longest)
        {
            failures.Add($"{ExhibitionRefreshOptions.SectionName}:{name} must be between one second and one hour, as 00:00:03.");
        }
    }
}

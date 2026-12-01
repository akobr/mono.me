using Microsoft.Extensions.Options;

namespace _42.Platform.Exhibition.Director.Hosting;

// The machine of the Director may write every view of the project: the platform has no narrower right. So that the
// view default is never written holds by this refusal, not by a privilege.
internal sealed class DirectorStageOptionsValidator : IValidateOptions<DirectorStageOptions>
{
    private readonly IHostEnvironment _environment;

    public DirectorStageOptionsValidator(IHostEnvironment environment)
    {
        _environment = environment;
    }

    public ValidateOptionsResult Validate(string? name, DirectorStageOptions options)
    {
        var failures = new List<string>();

        Check(options.Organization, nameof(options.Organization), failures);
        Check(options.Project, nameof(options.Project), failures);
        Check(options.View, nameof(options.View), failures);

        if (!_environment.IsDevelopment()
            && string.Equals(options.View?.Trim(), DirectorStageOptions.DefaultViewName, StringComparison.OrdinalIgnoreCase))
        {
            failures.Add(
                $"{DirectorStageOptions.SectionName}:View is '{DirectorStageOptions.DefaultViewName}'. Outside Development the stage is a view of its own: "
                + "the view default stays what its seed holds.");
        }

        return failures.Count > 0 ? ValidateOptionsResult.Fail(failures) : ValidateOptionsResult.Success;
    }

    // A name is a segment of the path of every write.
    private static void Check(string? value, string member, List<string> failures)
    {
        if (string.IsNullOrWhiteSpace(value)
            || !value.All(character => char.IsAsciiLetterOrDigit(character) || character is '.' or '-' or '_'))
        {
            failures.Add($"{DirectorStageOptions.SectionName}:{member} must be a name of letters, digits, dots, hyphens and underscores.");
        }
    }
}

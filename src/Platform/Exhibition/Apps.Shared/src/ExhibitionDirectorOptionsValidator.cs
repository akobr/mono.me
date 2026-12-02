using Microsoft.Extensions.Options;

namespace _42.Platform.Exhibition.Apps.Shared;

internal sealed class ExhibitionDirectorOptionsValidator : IValidateOptions<ExhibitionDirectorOptions>
{
    public ValidateOptionsResult Validate(string? name, ExhibitionDirectorOptions options)
    {
        return string.IsNullOrWhiteSpace(options.Url) || StageWatch.TryGetStageAddress(options.Url, out _)
            ? ValidateOptionsResult.Success
            : ValidateOptionsResult.Fail($"{ExhibitionDirectorOptions.SectionName}:Url must be an absolute http or https address without a query, as https://director.example.");
    }
}

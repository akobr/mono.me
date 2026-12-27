using Microsoft.Extensions.Options;

namespace _42.Crumble;

internal sealed class TableJournalSettingsValidator : IValidateOptions<TableJournalSettings>
{
    public ValidateOptionsResult Validate(string? name, TableJournalSettings options)
    {
        return options.MaxPayloadSize < 1
            ? ValidateOptionsResult.Fail($"{nameof(options.MaxPayloadSize)} must be at least 1, or null for no limit, but is {options.MaxPayloadSize}.")
            : ValidateOptionsResult.Success;
    }
}

using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Options;

namespace _42.Platform.Storyteller.Features;

// A list of names in the app settings, as they are written: the binder leaves out what it can't convert without a word, so
// in a list of what is turned off a typo would leave it on.
public sealed class EnumListValidator<TOptions, TEnum> : IValidateOptions<TOptions>
    where TOptions : class
    where TEnum : struct, Enum
{
    private readonly IConfigurationSection _list;

    public EnumListValidator(IConfigurationSection list)
    {
        _list = list;
    }

    public ValidateOptionsResult Validate(string? name, TOptions options)
    {
        if (!string.IsNullOrEmpty(_list.Value))
        {
            return ValidateOptionsResult.Fail($"{_list.Path} is a list with a setting per name ({_list.Path}:0, {_list.Path}:1, …), not the one value '{_list.Value}'.");
        }

        var names = Enum.GetNames<TEnum>();
        var problems = _list.GetChildren()
            .Where(item => !names.Contains(item.Value, StringComparer.OrdinalIgnoreCase))
            .Select(item => $"{item.Path} is '{item.Value}', but only {string.Join(", ", names)} can be named there.")
            .ToList();

        return problems.Count > 0 ? ValidateOptionsResult.Fail(problems) : ValidateOptionsResult.Success;
    }
}

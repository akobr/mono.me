using Microsoft.Extensions.Options;
using Orleans.Hosting;

namespace _42.Crumble;

/// <summary>Stops the start of a silo with a setting that would fail only at a later tick.</summary>
internal sealed class VolumePoolingSettingsValidator(IOptions<ReminderOptions> reminders) : IValidateOptions<VolumePoolingSettings>
{
    public ValidateOptionsResult Validate(string? name, VolumePoolingSettings options)
    {
        var minimum = reminders.Value.MinimumReminderPeriod;
        var failures = new List<string>();

        if (options.PoolingInterval < minimum || options.PoolingInterval <= TimeSpan.Zero)
        {
            failures.Add($"{nameof(VolumePoolingSettings)}.{nameof(options.PoolingInterval)} is {options.PoolingInterval}, but the shortest period of a reminder is {minimum}.");
        }

        if (options.SettlingTime < TimeSpan.Zero)
        {
            failures.Add($"{nameof(VolumePoolingSettings)}.{nameof(options.SettlingTime)} must not be negative, but is {options.SettlingTime}.");
        }

        return failures.Count > 0 ? ValidateOptionsResult.Fail(failures) : ValidateOptionsResult.Success;
    }
}

using Microsoft.Extensions.Options;
using Orleans.Hosting;

namespace _42.Crumble;

/// <summary>Stops the start of a silo with a setting that would fail only at a later tick.</summary>
internal sealed class VolumePoolingSettingsValidator(IOptions<ReminderOptions> reminders) : IValidateOptions<VolumePoolingSettings>
{
    public ValidateOptionsResult Validate(string? name, VolumePoolingSettings options)
    {
        var minimum = reminders.Value.MinimumReminderPeriod;
        var now = DateTimeOffset.UtcNow;
        var settings = $"Volumes in the store '{name}': {nameof(VolumePoolingSettings)}";
        var failures = new List<string>();

        if (options.PoolingInterval < minimum || options.PoolingInterval <= TimeSpan.Zero)
        {
            failures.Add($"{settings}.{nameof(options.PoolingInterval)} is {options.PoolingInterval}, but the shortest period of a reminder is {minimum}.");
        }
        else if (options.PoolingInterval > DateTimeOffset.MaxValue - now)
        {
            failures.Add($"{settings}.{nameof(options.PoolingInterval)} is {options.PoolingInterval}, but there is no date for a tick after the year 9999.");
        }

        if (options.SettlingTime < TimeSpan.Zero)
        {
            failures.Add($"{settings}.{nameof(options.SettlingTime)} must not be negative, but is {options.SettlingTime}.");
        }
        else if (options.SettlingTime > now - DateTimeOffset.MinValue)
        {
            failures.Add($"{settings}.{nameof(options.SettlingTime)} is {options.SettlingTime}, but there is no date for a sweep that ends before the year 1.");
        }

        return failures.Count > 0 ? ValidateOptionsResult.Fail(failures) : ValidateOptionsResult.Success;
    }
}

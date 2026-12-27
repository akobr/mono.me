using Microsoft.Extensions.Options;
using Orleans.Hosting;

namespace _42.Crumble;

/// <summary>Stops the start of a silo whose interval Orleans would refuse only at a later tick.</summary>
internal sealed class TimeEventsSettingsValidator(IOptions<ReminderOptions> reminders) : IValidateOptions<TimeEventsSettings>
{
    public ValidateOptionsResult Validate(string? name, TimeEventsSettings options)
    {
        var minimum = reminders.Value.MinimumReminderPeriod;

        return options.SchedulingInterval >= minimum && options.SchedulingInterval > TimeSpan.Zero
            ? ValidateOptionsResult.Success
            : ValidateOptionsResult.Fail(
                $"{nameof(TimeEventsSettings)}.{nameof(TimeEventsSettings.SchedulingInterval)} is {options.SchedulingInterval}, but the shortest period of a reminder is {minimum}.");
    }
}

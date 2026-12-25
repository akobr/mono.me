using Microsoft.Extensions.Options;
using Orleans.Hosting;

namespace _42.Crumble;

/// <summary>Stops the start of a silo whose interval Orleans would refuse only at a later tick.</summary>
internal sealed class TimeActionsSettingsValidator(IOptions<ReminderOptions> reminders) : IValidateOptions<TimeActionsSettings>
{
    public ValidateOptionsResult Validate(string? name, TimeActionsSettings options)
    {
        var minimum = reminders.Value.MinimumReminderPeriod;

        return options.SchedulingInterval >= minimum && options.SchedulingInterval > TimeSpan.Zero
            ? ValidateOptionsResult.Success
            : ValidateOptionsResult.Fail(
                $"{nameof(TimeActionsSettings)}.{nameof(TimeActionsSettings.SchedulingInterval)} is {options.SchedulingInterval}, but the shortest period of a reminder is {minimum}.");
    }
}

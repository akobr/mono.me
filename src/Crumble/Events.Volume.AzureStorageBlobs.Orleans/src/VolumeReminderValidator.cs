using Microsoft.Extensions.Options;
using Orleans.Hosting;

namespace _42.Crumble;

/// <summary>Stops the start of a silo also with an interval that Orleans refuses for the reminder of a volume.</summary>
internal sealed class VolumeReminderValidator(IOptions<ReminderOptions> reminders) : VolumePoolingSettingsValidator
{
    protected override string? FindTooShort(TimeSpan interval)
    {
        var minimum = reminders.Value.MinimumReminderPeriod;
        return interval < minimum || interval <= TimeSpan.Zero ? $"the shortest period of a reminder is {minimum}" : null;
    }
}

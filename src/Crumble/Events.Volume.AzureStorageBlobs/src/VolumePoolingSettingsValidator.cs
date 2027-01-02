using Microsoft.Extensions.Options;

namespace _42.Crumble;

/// <summary>Stops the start of a host with a setting that would fail only at a later sweep.</summary>
internal class VolumePoolingSettingsValidator : IValidateOptions<VolumePoolingSettings>
{
    public ValidateOptionsResult Validate(string? name, VolumePoolingSettings options)
    {
        var now = DateTimeOffset.UtcNow;
        var failures = new List<string>();

        if (FindTooShort(options.PoolingInterval) is { } reason)
        {
            failures.Add($"{nameof(VolumePoolingSettings)}.{nameof(options.PoolingInterval)} is {options.PoolingInterval}, but {reason}.");
        }
        else if (options.PoolingInterval > DateTimeOffset.MaxValue - now)
        {
            failures.Add($"{nameof(VolumePoolingSettings)}.{nameof(options.PoolingInterval)} is {options.PoolingInterval}, but there is no date for a tick after the year 9999.");
        }

        if (options.SettlingTime < TimeSpan.Zero)
        {
            failures.Add($"{nameof(VolumePoolingSettings)}.{nameof(options.SettlingTime)} must not be negative, but is {options.SettlingTime}.");
        }
        else if (options.SettlingTime > now - DateTimeOffset.MinValue)
        {
            failures.Add($"{nameof(VolumePoolingSettings)}.{nameof(options.SettlingTime)} is {options.SettlingTime}, but there is no date for a sweep that ends before the year 1.");
        }

        return failures.Count > 0 ? ValidateOptionsResult.Fail(failures) : ValidateOptionsResult.Success;
    }

    /// <summary>Gives the reason why the host cannot sweep as often as this, or <see langword="null"/> when it can.</summary>
    protected virtual string? FindTooShort(TimeSpan interval) => interval > TimeSpan.Zero ? null : "it must be longer than zero";
}

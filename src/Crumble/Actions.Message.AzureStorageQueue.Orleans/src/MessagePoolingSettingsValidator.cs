using Microsoft.Extensions.Options;

namespace _42.Crumble;

internal sealed class MessagePoolingSettingsValidator : IValidateOptions<MessagePoolingSettings>
{
    // the limits of Azure Storage queues
    private const int MaxBatchSize = 32;
    private static readonly TimeSpan MinVisibilityTimeout = TimeSpan.FromSeconds(1);
    private static readonly TimeSpan MaxVisibilityTimeout = TimeSpan.FromDays(7);

    // a message usually lives for 7 days, and has to come again in them after a failure
    private static readonly TimeSpan MaxPause = TimeSpan.FromDays(1);

    public ValidateOptionsResult Validate(string? name, MessagePoolingSettings options)
    {
        var failures = new List<string>();

        if (options.PoolingMinInterval <= TimeSpan.Zero)
        {
            failures.Add($"{nameof(options.PoolingMinInterval)} must be more than zero, but is {options.PoolingMinInterval}.");
        }

        if (options.PoolingMaxInterval < options.PoolingMinInterval)
        {
            failures.Add($"{nameof(options.PoolingMaxInterval)} must be at least {nameof(options.PoolingMinInterval)}, but {options.PoolingMaxInterval} is less than {options.PoolingMinInterval}.");
        }

        if (options.PoolingMaxInterval > MaxPause)
        {
            failures.Add($"{nameof(options.PoolingMaxInterval)} must be at most {MaxPause}, but is {options.PoolingMaxInterval}.");
        }

        if (options.BatchSize is < 1 or > MaxBatchSize)
        {
            failures.Add($"{nameof(options.BatchSize)} must be 1 to {MaxBatchSize}, but is {options.BatchSize}.");
        }

        if (options.VisibilityTimeout < MinVisibilityTimeout || options.VisibilityTimeout > MaxVisibilityTimeout)
        {
            failures.Add($"{nameof(options.VisibilityTimeout)} must be {MinVisibilityTimeout} to {MaxVisibilityTimeout}, but is {options.VisibilityTimeout}.");
        }

        if (options.MaxDequeueCount < 1)
        {
            failures.Add($"{nameof(options.MaxDequeueCount)} must be at least 1, but is {options.MaxDequeueCount}.");
        }

        return failures.Count > 0 ? ValidateOptionsResult.Fail(failures) : ValidateOptionsResult.Success;
    }
}

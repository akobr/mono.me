using System;

namespace _42.Platform.Cli.Services;

/// <summary>
/// Waits for an export or an import of a view: polls every second, then every two and three seconds, until the job ends
/// or the timeout runs out.
/// </summary>
public class TransferPolling : JobPolling
{
    private static readonly TimeSpan[] Delays =
    [
        TimeSpan.FromSeconds(1),
        TimeSpan.FromSeconds(1),
        TimeSpan.FromSeconds(1),
        TimeSpan.FromSeconds(2),
        TimeSpan.FromSeconds(2),
        TimeSpan.FromSeconds(3),
    ];

    public TransferPolling()
        : base(Delays)
    {
    }
}

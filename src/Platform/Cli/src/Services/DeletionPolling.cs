using System;

namespace _42.Platform.Cli.Services;

/// <summary>
/// Waits for the purge of a deleted organization, project or view (--wait). The purge runs from a timer of the API once
/// a minute, never earlier than two minutes after the delete, and takes minutes, so the deletion is read again after a few
/// seconds at first and then every fifteen seconds.
/// </summary>
public class DeletionPolling : JobPolling
{
    private static readonly TimeSpan[] Delays =
    [
        TimeSpan.FromSeconds(2),
        TimeSpan.FromSeconds(3),
        TimeSpan.FromSeconds(5),
        TimeSpan.FromSeconds(10),
        TimeSpan.FromSeconds(15),
    ];

    public DeletionPolling()
        : base(Delays)
    {
    }
}

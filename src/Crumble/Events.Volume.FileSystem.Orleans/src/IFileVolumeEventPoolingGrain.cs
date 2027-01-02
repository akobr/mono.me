using Orleans.Concurrency;

namespace _42.Crumble;

/// <summary>Polls one volume of files for the whole cluster. The key is <c>VolumePooling:</c> followed by the key of the volume.</summary>
/// <remarks>
/// Each silo that starts says which folders its crumbs need. During an update the grain can be on a silo of the old version,
/// which does not know the crumbs of the new one, and has to list their folders all the same: only then is a file that comes
/// later a new one.
/// </remarks>
internal interface IFileVolumeEventPoolingGrain : IGrainWithStringKey
{
    /// <summary>
    /// Whether the volume is already polled, and each of the folders is listed or comes next. It answers during a page too,
    /// while <see cref="StartPooling"/> waits for its end, which can take longer than a call may.
    /// </summary>
    /// <returns><c>false</c> when the polling has to be started.</returns>
    [AlwaysInterleave]
    Task<bool> IsPooling(string[] parts);

    /// <summary>Makes sure that the volume is polled and the folders are listed. A polling that already runs goes on as before.</summary>
    /// <returns>A task that completes when the reminder of the polling is registered. It does not wait for the listing.</returns>
    Task StartPooling(string[] parts);
}

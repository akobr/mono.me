using Orleans.Concurrency;

namespace _42.Crumble;

/// <summary>Polls one volume for the whole cluster. The key is <c>VolumePooling:</c> followed by the key of the volume.</summary>
internal interface IVolumeActionPoolingGrain : IGrainWithStringKey
{
    /// <summary>
    /// Whether the volume is already polled. It answers during a page too, while <see cref="StartPooling"/> waits for its
    /// end, which can take longer than a call may.
    /// </summary>
    /// <returns><c>false</c> when the polling has to be started.</returns>
    [AlwaysInterleave]
    Task<bool> IsPooling();

    /// <summary>Makes sure that the volume is polled. A polling that already runs goes on as before.</summary>
    /// <returns>A task that completes when the reminder of the polling is registered.</returns>
    Task StartPooling();
}

using System.IO.Abstractions;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Orleans.Placement;
using Orleans.Reminders;
using Orleans.Storage;
using Orleans.Timers;

namespace _42.Crumble;

/// <summary>
/// Polls a folder. It compares each file with what it remembers of it, because a file can come into the volume with old
/// times: when it is moved, unpacked, or copied with its time.
/// </summary>
/// <remarks>The grain of a new volume begins on the silo that starts it, because no other one has to know the volume yet.</remarks>
[PreferLocalPlacement]
internal sealed class FileVolumeEventPoolingGrain(
    IEventRegistry registry,
    IOptions<VolumeMap> map,
    IReminderRegistry reminders,
    ITimerRegistry timers,
    [PersistentState("pooling")] IPersistentState<FileVolumeEventPoolingState> persistence,
    IGrainContext context,
    IServiceProvider services,
    IOptionsMonitor<VolumePoolingSettings> settings,
    IHostApplicationLifetime lifetime,
    [FromKeyedServices(ReminderTimeProviderNames.Reminders)] TimeProvider clock,
    ILogger<FileVolumeEventPoolingGrain> logger,
    IFileSystem? fileSystem = null)
    : VolumePoolingGrain<FileVolumeEventPoolingState>(FileStorage.StoreName, registry, map, reminders, timers, persistence, context, services, settings, lifetime, logger), IFileVolumeEventPoolingGrain
{
    /// <summary>The parts that silos have asked for, and that nobody has listed yet.</summary>
    private readonly HashSet<string> _asked = new(StringComparer.Ordinal);

    /// <summary>The ones of them that the log already has as waiting for a volume that is empty.</summary>
    private readonly HashSet<string> _waiting = new(StringComparer.Ordinal);

    /// <summary>The sweep that runs, from its first page to its last one.</summary>
    private FileSweep? _sweep;

    protected override bool HasStore => fileSystem is not null && Registration?.Folder is not null;

    protected override bool IsBegun => State.Parts is not null;

    /// <summary>
    /// A part has to be listed once before a file in it can be new. With the first tick, one interval later, all files that
    /// come until then would count as old.
    /// </summary>
    protected override bool IsSweepUrgent => GetUnlisted().Any();

    /// <remarks>It can run in the middle of a page. So it only notes the parts, and the sweep that runs is followed by one for them.</remarks>
    public async Task<bool> IsPooling(string[] parts)
    {
        Note(parts);
        return (_sweep is not null || !IsSweepUrgent) && await IsPooling();
    }

    public Task StartPooling(string[] parts)
    {
        Note(parts);
        return StartPooling();
    }

    protected override FileVolumeEventPoolingState Begin() => new(Parts: []);

    protected override async Task<bool> HandlePageAsync()
    {
        var sweep = _sweep ??= await CreateSweepAsync();
        var goesOn = false;

        try
        {
            goesOn = await HandlePageAsync(sweep);
        }
        finally
        {
            if (!goesOn)
            {
                _sweep = null;
            }
        }

        // Nothing is awaited since then. So a silo that asks for a part has either found a sweep, and the part is seen here,
        // or it finds none and starts one. A sweep that could not finish waits for the next tick.
        return goesOn || (sweep.IsComplete && IsStored && IsSweepUrgent);
    }

    /// <remarks>
    /// Only the parts that are not listed. This silo can have no crumb for them, and would take their new files for ones that
    /// start nothing.
    /// </remarks>
    private void Note(string[] parts) => _asked.UnionWith(parts.Where(part => !State.IsListed(part)));

    /// <summary>Gets the parts that somebody needs, and that no sweep has listed yet.</summary>
    private IEnumerable<string> GetUnlisted() => Crumbs.GetParts().Union(_asked).Where(part => !State.IsListed(part));

    private async Task<FileSweep> CreateSweepAsync()
    {
        // a state that is too large would never be stored, and only files that are gone can make it smaller
        var onlyForgets = !IsStored && !await TryStoreAsync(State);
        Count = default;

        return new FileSweep(
            new VolumeFolder(fileSystem!, Registration!.Folder!),
            VolumeKey,
            State,
            Crumbs.GetParts().Concat(_asked).WithoutCovered(),
            Crumbs,
            Settings.SettlingTime,
            clock,
            logger)
        {
            OnlyForgets = onlyForgets,
        };
    }

    /// <summary>Handles the next page of a sweep.</summary>
    /// <returns>Whether the sweep has another one.</returns>
    private async Task<bool> HandlePageAsync(FileSweep sweep)
    {
        List<FoundFile> found;

        try
        {
            // it blocks its thread, and a disk that hangs must not hold up the stop of the silo
            found = await Task.Run(() => sweep.ReadPage(Settings.PageSize)).WaitAsync(Stopping);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            logger.LogWarning(exception, "The volume '{VolumeKey}' cannot be read. Nothing is forgotten, and the next tick tries again.", VolumeKey);
            return false;
        }

        if (sweep.IsVolumeEmpty)
        {
            if (!State.WasEmpty)
            {
                logger.LogWarning(
                    "The volume '{VolumeKey}' had files, and now it has nothing at all. Its disk may not be mounted, so nothing is forgotten. A file that comes back with another time or length is new.",
                    VolumeKey);
                await TryStoreAsync(State with { WasEmpty = true });
            }

            WarnOfUnlisted();
            return false;
        }

        var (hasStarted, isStopped) = await StartCrumbsAsync(sweep, found);

        if (!isStopped && sweep.IsComplete)
        {
            await EndAsync(sweep);
            return false;
        }

        if (hasStarted && !await TryStoreAsync(sweep.CreateState()))
        {
            return false;
        }

        // the crumbs that have started are stored, and the next sweep finds the rest
        Stopping.ThrowIfCancellationRequested();
        return true;
    }

    /// <summary>
    /// Says which parts wait until the volume has something again, for each part once as long as the grain is in memory. An
    /// empty volume can be a disk that is not mounted, and all files on it would be new when the parts counted as listed now.
    /// </summary>
    private void WarnOfUnlisted()
    {
        string[] parts = [.. GetUnlisted().Where(_waiting.Add)];

        if (parts.Length > 0)
        {
            logger.LogWarning(
                "The volume '{VolumeKey}' has nothing in it, so '{Parts}' cannot be listed for the first time. The files that are there at the first listing start no crumb.",
                VolumeKey,
                string.Join("', '", parts));
        }
    }

    /// <summary>Starts the crumbs of the files, until the silo stops.</summary>
    private async Task<(bool HasStarted, bool IsStopped)> StartCrumbsAsync(FileSweep sweep, List<FoundFile> found)
    {
        var hasStarted = false;

        foreach (var file in found)
        {
            try
            {
                // between two files only: the state can say that a file is done, but not for which of its crumbs
                Stopping.ThrowIfCancellationRequested();

                foreach (var crumb in file.Crumbs)
                {
                    await StartCrumbAsync(crumb.Event, file.Path);
                }
            }
            catch (Exception) when (Stopping.IsCancellationRequested)
            {
                return (hasStarted, IsStopped: true);
            }

            Count = Count with { Found = Count.Found + 1 };
            sweep.Remember(file);
            hasStarted = true;
        }

        return (hasStarted, IsStopped: false);
    }

    private async Task EndAsync(FileSweep sweep)
    {
        if (sweep.CreateLastState() is { } state && !await TryStoreAsync(state))
        {
            return;
        }

        _asked.RemoveWhere(State.IsListed);
        Count = Count with { Listed = sweep.Listed };

        logger.Log(
            Count.Found > 0 ? LogLevel.Information : LogLevel.Debug,
            "The volume '{VolumeKey}' is swept: {Listed} files listed, {Found} of them new or changed, {Started} crumbs started.",
            VolumeKey,
            Count.Listed,
            Count.Found,
            Count.Started);
    }

    /// <returns>Whether the storage has the state. If not, each tick tries it again before anything else.</returns>
    private async Task<bool> TryStoreAsync(FileVolumeEventPoolingState state)
    {
        try
        {
            await StoreAsync(state);
            return true;
        }
        catch (Exception exception) when (exception is not InconsistentStateException)
        {
            logger.LogWarning(
                exception,
                "The state of the volume '{VolumeKey}' cannot be stored, and no crumb starts until it is. It has {Count} files in {Size} bytes, which can be too large for the grain storage.",
                VolumeKey,
                new KnownFiles(state.Files).Count,
                state.Files?.Length ?? 0);
            return false;
        }
    }
}

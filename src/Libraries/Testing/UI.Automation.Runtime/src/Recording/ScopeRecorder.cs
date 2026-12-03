using _42.Testing.UI.Automation.Runtime.Settings;
using Microsoft.Playwright;

namespace _42.Testing.UI.Automation.Runtime.Recording;

// The screencast of one test's page in recording mode: started right after the page opened (tracing runs already, so
// the trace holds Page.screencastStart, the video's first frame), with the action labels and cursor unless the test
// signs in itself; a chapter card per step, which lasts its duration, and a hold before the next card (both only with
// Recording:ChapterCards), so the captions of a step's last verifications show over the step; a hold before the end;
// stopped before the context closes.
internal sealed class ScopeRecorder(RecordingSettings settings, TimeProvider timeProvider, bool showActions)
{
    private IPage? page;
    private int hidden;

    public RecordingSettings Settings { get; } = settings;

    // Whether the action labels and cursor are on (Recording:ShowActions, and not for a test that signs in itself).
    public bool ShowsActions { get; } = showActions && settings.ShowActions;

    public string? VideoPath { get; private set; }

    public bool IsRecording => page is not null;

    public async Task StartAsync(IPage target, string videoPath)
    {
        ArgumentNullException.ThrowIfNull(target);
        ArgumentException.ThrowIfNullOrWhiteSpace(videoPath);

        await target.Screencast.StartAsync(new ScreencastStartOptions
        {
            Path = videoPath,
            Size = new() { Width = Settings.Width, Height = Settings.Height },
            Quality = Settings.Quality,
        });
        page = target;
        VideoPath = videoPath;

        if (ShowsActions)
        {
            await ShowActionsAsync(target);
        }
    }

    // The card of a step: its label and the expected result; returns after the card's duration.
    public async Task ShowChapterAsync(string label, string? expected)
    {
        if (page is not { } current || !Settings.ChapterCards)
        {
            return;
        }

        await current.Screencast.ShowChapterAsync(label, new ScreencastShowChapterOptions
        {
            Description = string.IsNullOrWhiteSpace(expected) ? null : $"Expected: {expected}",
            Duration = Settings.ChapterDuration(expected?.Length ?? 0),
        });
    }

    // Before the next step's card; without cards the next step follows at once.
    public Task HoldStepAsync(CancellationToken cancellationToken)
    {
        return IsRecording && Settings.ChapterCards ? HoldAsync(Settings.StepHoldMs, cancellationToken) : Task.CompletedTask;
    }

    // Hides the action labels until the returned handle is disposed, e.g. around a fill of a secret; nesting is fine.
    public async Task<IAsyncDisposable> HideActionsAsync()
    {
        if (page is not { } current || !ShowsActions)
        {
            return NoAction.Instance;
        }

        if (Interlocked.Increment(ref hidden) == 1)
        {
            await current.Screencast.HideActionsAsync();
        }

        return new ShowAgain(this, current);
    }

    // The pause on the last frame, before the last step ends.
    public Task HoldEndAsync()
    {
        return IsRecording ? HoldAsync(Settings.EndHoldMs, CancellationToken.None) : Task.CompletedTask;
    }

    // Stops the screencast, which saves the video to VideoPath. Idempotent.
    public async Task StopAsync()
    {
        if (Interlocked.Exchange(ref page, null) is { } current)
        {
            await current.Screencast.StopAsync();
        }
    }

    private Task ShowActionsAsync(IPage target)
    {
        return target.Screencast.ShowActionsAsync(new ScreencastShowActionsOptions
        {
            Cursor = ScreencastCursor.Pointer,
            Position = Settings.ActionPosition,
            Duration = Settings.ActionDurationMs,
        });
    }

    private Task HoldAsync(int milliseconds, CancellationToken cancellationToken)
    {
        return milliseconds <= 0 ? Task.CompletedTask : Task.Delay(TimeSpan.FromMilliseconds(milliseconds), timeProvider, cancellationToken);
    }

    internal sealed class NoAction : IAsyncDisposable
    {
        public static NoAction Instance { get; } = new();

        public ValueTask DisposeAsync()
        {
            return ValueTask.CompletedTask;
        }
    }

    private sealed class ShowAgain(ScopeRecorder recorder, IPage target) : IAsyncDisposable
    {
        private int disposed;

        public async ValueTask DisposeAsync()
        {
            if (Interlocked.Exchange(ref disposed, 1) != 0)
            {
                return;
            }

            if (Interlocked.Decrement(ref recorder.hidden) == 0 && recorder.page is not null)
            {
                await recorder.ShowActionsAsync(target);
            }
        }
    }
}

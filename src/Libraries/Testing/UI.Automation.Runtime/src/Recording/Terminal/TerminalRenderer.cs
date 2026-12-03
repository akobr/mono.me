using System.Diagnostics;
using System.Reflection;
using _42.Testing.UI.Automation.Runtime.Settings;
using Microsoft.Playwright;

namespace _42.Testing.UI.Automation.Runtime.Recording.Terminal;

// Renders a composed terminal into a video with Chromium's screencast, so a recording of a command-line tool plays like
// a recording of a page (the same VP8 WebM, frame size and captions): a page of the browser (terminal.html, embedded)
// replays the cast's output events on their clock while the screencast runs. The video starts when the screencast
// starts; the composition's clock starts a little later, its offset, measured here and added to the timeline.
public static class TerminalRenderer
{
    // The room the captions take: the step's line at the top, three verifications at the bottom.
    private const int CaptionRoomTop = 56;
    private const int CaptionRoomBottom = 120;

    private static readonly Lazy<string> Page = new(ReadPage);

    public static async Task<TerminalRendering> RenderAsync(IBrowser browser, TerminalComposition composition, RecordingSettings settings, string title, string videoPath)
    {
        ArgumentNullException.ThrowIfNull(browser);
        ArgumentNullException.ThrowIfNull(composition);
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentException.ThrowIfNullOrWhiteSpace(videoPath);

        var context = await browser.NewContextAsync(new BrowserNewContextOptions
        {
            ViewportSize = new ViewportSize { Width = settings.Width, Height = settings.Height },
            DeviceScaleFactor = 1,
        });
        try
        {
            var page = await context.NewPageAsync();
            await page.SetContentAsync(Page.Value);
            await page.EvaluateAsync("options => window.setup(options)", new
            {
                columns = settings.Terminal.Columns,
                rows = settings.Terminal.Rows,
                prompt = settings.Terminal.Prompt,
                title,
                captionRoomTop = CaptionRoomTop,
                captionRoomBottom = CaptionRoomBottom,
            });

            await page.Screencast.StartAsync(new ScreencastStartOptions
            {
                Path = videoPath,
                Size = new() { Width = settings.Width, Height = settings.Height },
                Quality = settings.Quality,
            });
            var clock = Stopwatch.StartNew();
            var offset = clock.Elapsed.TotalMilliseconds;
            var events = composition.Cast.Select(item => new object[] { item.Ms, item.Kind, item.Data }).ToArray();
            await page.EvaluateAsync("events => window.play(events)", events);

            var end = offset + composition.DurationMs;
            var rest = end - clock.Elapsed.TotalMilliseconds + settings.EndHoldMs;
            if (rest > 0)
            {
                await Task.Delay(TimeSpan.FromMilliseconds(rest));
            }

            var duration = clock.Elapsed.TotalMilliseconds;
            await page.Screencast.StopAsync();
            return new TerminalRendering(offset, duration);
        }
        finally
        {
            await context.CloseAsync();
        }
    }

    private static string ReadPage()
    {
        var assembly = typeof(TerminalRenderer).GetTypeInfo().Assembly;
        var name = assembly.GetManifestResourceNames().Single(resource => resource.EndsWith("terminal.html", StringComparison.Ordinal));
        using var stream = assembly.GetManifestResourceStream(name)!;
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }
}

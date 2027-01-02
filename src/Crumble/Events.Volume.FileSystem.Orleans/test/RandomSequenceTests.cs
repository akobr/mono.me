using Shouldly;
using Xunit;
using static _42.Crumble.Events.Volume.FileSystem.Orleans.UnitTests.TestPolling;

namespace _42.Crumble.Events.Volume.FileSystem.Orleans.UnitTests;

/// <summary>Long sequences of random changes. The seed in the name of a test that fails repeats it.</summary>
public class RandomSequenceTests
{
    private const int Runs = 5;

    private static readonly string[] Folders = [string.Empty, "in/", "in/a/", "in/a/b/", "out/", "out/a/"];

    private static readonly string[] Names = ["1.txt", "2.txt", "3.csv"];

    private static readonly EventModel<VolumeEventAttribute, string>[] Events =
    [
        On("in/**", "once"),
        On("in/a/*.txt", "once"),
        On("**/*.txt", "each", synchronized: true),
        On("out/2*", "once"),
        On("out/**", "each", synchronized: true),
        On("in/a/b/*", "each", synchronized: true),
        On(null, "all"),
    ];

    public static TheoryData<int> Seeds => [.. Enumerable.Range(0, 20)];

    /// <summary>Filters, rights, disks, pages and silos change, and each sweep does exactly what the model does.</summary>
    [Theory]
    [MemberData(nameof(Seeds))]
    public async Task Each_sweep_does_what_the_model_does(int seed)
    {
        for (var run = 0; run < Runs; run++)
        {
            var random = new Random((seed * 1_000) + run);
            var events = Choose(random);
            var polling = new TestPolling(events);
            var model = new VolumeModel();
            var denied = new HashSet<string>();
            var steps = new List<string> { Describe(events) };
            var started = 0;
            var isFirst = true;

            for (var step = 0; step < 25; step++)
            {
                for (var change = random.Next(4); change > 0; change--)
                {
                    steps.Add(ChangeFiles(polling.Folder, random));
                }

                if (random.Next(4) == 0)
                {
                    var folder = Folders[random.Next(Folders.Length)];
                    _ = denied.Add(folder) || denied.Remove(folder);
                    polling.Folder.Deny(folder, denied.Contains(folder));
                    steps.Add($"denied: {string.Join(", ", denied)}");
                }

                if (random.Next(6) == 0)
                {
                    events = Choose(random);
                    polling.Restart(events);
                    steps.Add("restart " + Describe(events));
                }

                polling.Settings.PageSize = random.Next(1, 12);
                polling.Pass(random.Next(3) == 0 ? TimeSpan.FromSeconds(10) : TimeSpan.FromMinutes(10));
                steps.Add("sweep");

                if (isFirst)
                {
                    await polling.StartAsync();
                    isFirst = false;
                }
                else
                {
                    await polling.TickAsync();
                }

                // another silo can take the grain between two pages
                while (polling.HasNextTurn)
                {
                    await polling.TurnAsync();

                    if (polling.HasNextTurn && random.Next(15) == 0)
                    {
                        polling.Restart(events);
                        await polling.TickAsync();
                    }
                }

                var expected = model.Sweep(polling, denied, events);
                var story = $"run {run}:\n{string.Join('\n', steps)}";
                polling.Started.Skip(started).ShouldBe(expected, ignoreOrder: true, story);
                new KnownFiles(polling.Stored.Files).Count.ShouldBe(model.KnownCount, story);
                (polling.Stored.Unlisted ?? []).ShouldBe(model.Unlisted, story);
                polling.Stored.WasEmpty.ShouldBe(model.WasEmpty, story);
                (model.WasEmpty ? [] : polling.Stored.UnreadSinceEmpty ?? []).ShouldBe(model.WasEmpty ? [] : model.UnreadSinceEmpty, story);
                started = polling.Started.Count();
            }
        }
    }

    private static EventModel<VolumeEventAttribute, string>[] Choose(Random random)
    {
        return [.. Events.OrderBy(_ => random.Next()).Take(random.Next(1, 4))];
    }

    private static string Describe(EventModel<VolumeEventAttribute, string>[] events)
    {
        return string.Join(", ", events.Select(static model => $"{model.CrumbKey} [{model.Event.PathFilter}]"));
    }

    private static string ChangeFiles(TestFolder folder, Random random)
    {
        // the file system in memory does not delete a locked file, which Linux does
        var locked = folder.AllFiles.Where(path => folder.GetFile(path).AllowedFileShare == FileShare.None).Select(GetName).ToArray();
        Array.ForEach(locked, path => folder.Lock(path, isLocked: false));
        var change = ChangeFile(folder, random);
        Array.ForEach(locked, path => folder.Lock(path, isLocked: change != "unlock " + path));
        return change;

        string GetName(string name) => folder.Path.GetRelativePath(folder.Root, name).Replace('\\', '/');
    }

    private static string ChangeFile(TestFolder folder, Random random)
    {
        var files = folder.Directory.GetFiles(folder.Root, "*", SearchOption.AllDirectories).Select(GetName).Order(StringComparer.Ordinal).ToArray();
        var path = Folders[random.Next(Folders.Length)] + Names[random.Next(Names.Length)];
        var some = files.Length > 0 ? files[random.Next(files.Length)] : path;

        switch (random.Next(files.Length > 0 ? 10 : 3))
        {
            case 0 or 1:
                // not empty: except on Windows an empty file is not opened, so its lock does not count
                folder.Write(path, new string('x', random.Next(1, 4)));
                return "write " + path;
            case 2:
                folder.MoveIn(path, TimeSpan.FromDays(random.Next(3)), "moved");
                return "move in " + path;
            case 3 or 4:
                folder.Delete(some);
                return "delete " + some;
            case 5 when folder.Directory.Exists(folder.Path.Join(folder.Root, "in")):
                folder.Delete("in/");
                return "delete in/";
            case 6 when some != path:
                folder.Rename(some, path);
                return $"rename {some} to {path}";
            case 7:
                folder.Lock(some);
                return "lock " + some;
            case 8:
                return "unlock " + some;
            case 9 when random.Next(4) == 0:
                Array.ForEach(folder.Directory.GetDirectories(folder.Root), name => folder.Directory.Delete(name, recursive: true));
                Array.ForEach(folder.Directory.GetFiles(folder.Root), folder.File.Delete);
                return "delete everything";
            default:
                return "nothing";
        }

        string GetName(string name) => folder.Path.GetRelativePath(folder.Root, name).Replace('\\', '/');
    }
}

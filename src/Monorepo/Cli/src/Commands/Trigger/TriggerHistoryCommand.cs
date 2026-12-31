using System;
using System.IO;
using System.IO.Abstractions;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using _42.CLI.Toolkit.Output;
using _42.Monorepo.Cli.Triggers;
using _42.Monorepo.Cli.Triggers.History;
using _42.Monorepo.Cli.Triggers.Output;
using McMaster.Extensions.CommandLineUtils;
using Microsoft.Extensions.Hosting;

namespace _42.Monorepo.Cli.Commands.Trigger;

[Command(CommandNames.HISTORY, Description = "Show what past commits should have started, and why. Only the git history is read, and nothing runs.")]
public class TriggerHistoryCommand : BaseTriggerCommand
{
    private const string PUSH = "push";
    private const string PULL_REQUEST = "pull-request";

    private readonly ITriggerHistoryService _historyService;
    private readonly IHostApplicationLifetime _lifetime;

    public TriggerHistoryCommand(
        IExtendedConsole console,
        ICommandContext context,
        ITriggerHistoryService historyService,
        IProcessEnvironment processEnvironment,
        IFileSystem fileSystem,
        IHostApplicationLifetime lifetime)
        : base(console, context, processEnvironment, fileSystem)
    {
        _historyService = historyService;
        _lifetime = lifetime;
    }

    [Argument(0, "<from>..<to>", "The commits that <to> has and <from> has not. A missing side is HEAD. The default is what the default branch does not have. When that branch is checked out and has nothing new, it is its last 50 commits.")]
    public string? Range { get; set; }

    [Option("--as", CommandOptionType.SingleValue, Description = "What the commits are replayed as: push (the default) or pull-request.")]
    public string? Kind { get; set; }

    [Option("--branch", CommandOptionType.SingleValue, Description = "The branch of the push. The default is the default branch.")]
    public string? Branch { get; set; }

    [Option("--target", CommandOptionType.SingleValue, Description = "The target branch of the pull request. The default is the default branch.")]
    public string? Target { get; set; }

    [Option("--source", CommandOptionType.SingleValue, Description = "The source branch of the pull request. The default is the branch that the range ends with.")]
    public string? Source { get; set; }

    [Option("--as-one", CommandOptionType.NoValue, Description = "Replay the whole range as one push or pull request, not commit by commit.")]
    public bool AsOne { get; set; }

    [Option("-i|--item", CommandOptionType.SingleValue, Description = "Show only the commits that affected this item, or something in it.")]
    public string? ItemPath { get; set; }

    [Option("-e|--event", CommandOptionType.SingleValue, Description = "Show only the commits that started this event.")]
    public string? EventName { get; set; }

    [Option("-x|--explain", CommandOptionType.NoValue, Description = "Show the whole plan of every commit: all affected items with their reasons, all skipped events and the changed files.")]
    public bool Explain { get; set; }

    [Option("-j|--json", CommandOptionType.SingleValue, Description = "Write the history as JSON into a file.")]
    public string? JsonFile { get; set; }

    [Option("--html", CommandOptionType.SingleValue, Description = "Write the history as a page into a file, to go through the commits in a browser. The page needs no network.")]
    public string? HtmlFile { get; set; }

    protected override Task<int?> ExecutePreconditionsAsync()
    {
        // The working tree does not count, so it needs no mrepo.json.
        return Task.FromResult<int?>(null);
    }

    protected override Task<int> ExecuteTriggerAsync()
    {
        try
        {
            // The host catches Ctrl+C, and a command that does not look at this token runs to its end.
            WriteHistory(_historyService.Replay(CreateRequest(), _lifetime.ApplicationStopping), _lifetime.ApplicationStopping);
            return Task.FromResult(ExitCodes.SUCCESS);
        }
        catch (OperationCanceledException)
        {
            return Task.FromResult(ExitCodes.WARNING_ABORTED);
        }
    }

    private static void Refuse(bool isUsed, string message)
    {
        if (isUsed)
        {
            throw new TriggerException(message);
        }
    }

    private void WriteHistory(TriggerHistory history, CancellationToken cancellationToken)
    {
        var version = typeof(TriggerHistoryCommand).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? "unknown";

        if (JsonFile is not null)
        {
            WriteFile(JsonFile, TriggerHistorySerializer.Serialize(history, version));
        }

        if (HtmlFile is not null)
        {
            WriteFile(HtmlFile, TriggerHistoryPage.Create(history, version));
        }

        foreach (var line in TriggerHistoryWriter.CreateText(history, Explain))
        {
            cancellationToken.ThrowIfCancellationRequested();
            WriteLine(line);
        }
    }

    private HistoryRequest CreateRequest()
    {
        // An empty value mostly comes from a variable of a script that is not set, and would look like a quiet history.
        foreach (var (name, value) in new[]
                 {
                     ("The range", Range),
                     ("--as", Kind),
                     ("--branch", Branch),
                     ("--target", Target),
                     ("--source", Source),
                     ("--item", ItemPath),
                     ("--event", EventName),
                     ("--json", JsonFile),
                     ("--html", HtmlFile),
                 })
        {
            Refuse(value is not null && string.IsNullOrWhiteSpace(value), $"{name} is empty.");
        }

        var kind = GetKind();
        Refuse(kind is TriggerKind.PullRequest && Branch is not null, "--branch is the branch of a push. A pull request has --source and --target.");
        Refuse(kind is TriggerKind.Push && (Source ?? Target) is not null, "--source and --target are the branches of a pull request: add '--as pull-request'. A push has --branch.");

        Refuse(JsonFile is not null && HtmlFile is not null && IsSameFile(JsonFile, HtmlFile), "--json and --html are the same file.");

        return new HistoryRequest
        {
            Range = Range,
            Kind = kind,
            Branch = Branch,
            Target = Target,
            Source = Source,
            AsOne = AsOne,
            Filter = new HistoryFilter
            {
                Item = ItemPath is null ? null : RepositoryPath.Normalize(ItemPath),
                Event = EventName,
            },
        };
    }

    private bool IsSameFile(string firstPath, string secondPath)
    {
        var first = FileSystem.Path.GetFullPath(firstPath);
        var second = FileSystem.Path.GetFullPath(secondPath);

        return first.Equals(second, StringComparison.Ordinal)
               || (first.Equals(second, StringComparison.OrdinalIgnoreCase) && IsCaseIgnored(first, second));
    }

    /// <summary>
    /// Not every folder is like its system: a folder of Windows that is mounted in Linux ignores the case of a name, and a volume of
    /// macOS can know it. Only a try tells it.
    /// </summary>
    /// <param name="first">A full path.</param>
    /// <param name="second">The same path with other cases of its letters.</param>
    private bool IsCaseIgnored(string first, string second)
    {
        var folder = FileSystem.Path.GetDirectoryName(first);

        // What does not exist yet will be like the folder that it is created in.
        while (folder is not null && !FileSystem.Directory.Exists(folder))
        {
            folder = FileSystem.Path.GetDirectoryName(folder);
        }

        if (folder is null)
        {
            // Without a root there is nothing to replace, and writing has its own message.
            return false;
        }

        var name = $".mrepo-{Guid.NewGuid():N}";
        var probe = FileSystem.Path.Combine(folder, name);

        try
        {
            // A folder, because the root of the Windows drive allows no files.
            FileSystem.Directory.CreateDirectory(probe);

            try
            {
                // The paths differ only in case, so the folder is as long in the second one.
                return FileSystem.Directory.Exists(FileSystem.Path.Combine(second[..folder.Length], name.ToUpperInvariant()));
            }
            finally
            {
                FileSystem.Directory.Delete(probe);
            }
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            // Files that exist already could still be replaced there, so a guess is not enough.
            throw new TriggerException($"--json and --html differ only in case, and '{folder}' does not let mrepo find out whether they are the same file: {exception.Message} Choose names that differ in more.");
        }
    }

    // The parser knows only the names of an enum, and they have no dash.
    private TriggerKind GetKind()
    {
        return Kind?.ToLowerInvariant() switch
        {
            null or PUSH => TriggerKind.Push,
            PULL_REQUEST => TriggerKind.PullRequest,
            _ => throw new TriggerException($"'{Kind}' is no kind of a trigger. Write '--as {PUSH}' or '--as {PULL_REQUEST}'."),
        };
    }
}

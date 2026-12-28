using System;
using System.IO.Abstractions;
using System.Threading.Tasks;
using _42.CLI.Toolkit.Output;
using _42.Monorepo.Cli.Triggers;
using _42.Monorepo.Cli.Triggers.History;
using _42.Monorepo.Cli.Triggers.Output;
using McMaster.Extensions.CommandLineUtils;

namespace _42.Monorepo.Cli.Commands.Trigger;

[Command(CommandNames.HISTORY, Description = "Show what past commits should have started, and why. Only the git history is read, and nothing runs.")]
public class TriggerHistoryCommand : BaseTriggerCommand
{
    private const string PUSH = "push";
    private const string PULL_REQUEST = "pull-request";

    private readonly ITriggerHistoryService _historyService;

    public TriggerHistoryCommand(
        IExtendedConsole console,
        ICommandContext context,
        ITriggerHistoryService historyService,
        IProcessEnvironment processEnvironment,
        IFileSystem fileSystem)
        : base(console, context, processEnvironment, fileSystem)
    {
        _historyService = historyService;
    }

    [Argument(0, "<from>..<to>", "The commits that <to> has and <from> has not. A missing side is HEAD. The default is what the default branch does not have, or else its last 50 commits.")]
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

    protected override Task<int?> ExecutePreconditionsAsync()
    {
        // The working tree does not count, so it needs no mrepo.json.
        return Task.FromResult<int?>(null);
    }

    protected override Task<int> ExecuteTriggerAsync()
    {
        var history = _historyService.Replay(CreateRequest());

        foreach (var line in TriggerHistoryWriter.CreateText(history, Explain))
        {
            WriteLine(line);
        }

        return Task.FromResult(ExitCodes.SUCCESS);
    }

    private static void Refuse(bool isUsed, string message)
    {
        if (isUsed)
        {
            throw new TriggerException(message);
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
                 })
        {
            Refuse(value is not null && string.IsNullOrWhiteSpace(value), $"{name} is empty.");
        }

        var kind = GetKind();
        Refuse(kind is TriggerKind.PullRequest && Branch is not null, "--branch is the branch of a push. A pull request has --source and --target.");
        Refuse(kind is TriggerKind.Push && (Source ?? Target) is not null, "--source and --target are the branches of a pull request: add '--as pull-request'. A push has --branch.");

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

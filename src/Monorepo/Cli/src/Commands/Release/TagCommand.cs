using System.Linq;
using System.Threading.Tasks;
using _42.CLI.Toolkit.Output;
using _42.Monorepo.Cli.Commands.Release.Unattended;
using _42.Monorepo.Cli.Extensions;
using _42.Monorepo.Cli.Git;
using _42.Monorepo.Cli.Operations;
using _42.Monorepo.Cli.Triggers.Output;
using _42.Monorepo.Cli.Triggers.Ranges;
using McMaster.Extensions.CommandLineUtils;

namespace _42.Monorepo.Cli.Commands.Release
{
    [Command(CommandNames.TAG, Description = "Create new git tag after a release.")]
    public class TagCommand : BaseCommand
    {
        private const string DEFAULT_REMOTE = "origin";

        private readonly IGitRepositoryService _repositoryService;
        private readonly ReleaseHistory _history;
        private readonly UnattendedTag _unattendedTag;
        private readonly PlainOutput _output;

        public TagCommand(
            IExtendedConsole console,
            ICommandContext context,
            IGitRepositoryService repositoryService,
            ReleaseHistory history,
            UnattendedTag unattendedTag,
            PlainOutput output)
            : base(console, context)
        {
            _repositoryService = repositoryService;
            _history = history;
            _unattendedTag = unattendedTag;
            _output = output;
        }

        [Argument(0, "tag", Description = "With --yes or --dry-run: the tag of the release, such as 'Shop/v.1.1.0'. Without it the newest release commit is taken.")]
        public string? Tag { get; set; }

        [Option("-y|--yes", CommandOptionType.NoValue, Description = "Ask nothing. Create the tag and push it.")]
        public bool IsConfirmed { get; set; }

        [Option("-n|--dry-run", CommandOptionType.NoValue, Description = "Ask nothing. Check everything and show the tag, but change nothing.")]
        public bool IsDryRun { get; set; }

        [Option("--remote <NAME>", CommandOptionType.SingleValue, Description = "With --yes or --dry-run: the remote to push to, by default 'origin'.")]
        public string? Remote { get; set; }

        /// <summary>
        /// Gets or sets the command above this one. In 'mrepo release --dry-run tag' it has the option.
        /// </summary>
        public ReleaseCommand? Parent { get; set; }

        protected override Task<int> ExecuteAsync()
        {
            if (Parent is { Version: not null } or { Publishing: not null })
            {
                _output.WriteError("--version and --publish are only for 'mrepo release'. A tag has the version of its release commit.");
                return Task.FromResult(ExitCodes.ERROR_WRONG_INPUT);
            }

            var isDryRun = IsDryRun || Parent is { IsDryRun: true };
            var remote = Remote ?? Parent?.Remote;

            if (isDryRun || IsConfirmed || Parent is { IsConfirmed: true })
            {
                return _unattendedTag.ExecuteAsync(Tag, remote ?? DEFAULT_REMOTE, isDryRun);
            }

            if (Tag is not null || remote is not null)
            {
                _output.WriteError("The name of a tag and --remote are only for the command without questions. Add --yes, or --dry-run to see what would happen.");
                return Task.FromResult(ExitCodes.ERROR_WRONG_INPUT);
            }

            return Task.FromResult(ExecuteWithQuestions());
        }

        private int ExecuteWithQuestions()
        {
            using var repo = _repositoryService.BuildRepository();

            if (!_history.IsOnReleaseBranch(repo))
            {
                Console.WriteImportant(
                    "The current branch is not releasable: ",
                    repo.Head.FriendlyName.ThemedHighlight(Console.Theme));
                return ExitCodes.ERROR_WRONG_PLACE;
            }

            if (repo.IsShallow())
            {
                _output.WriteError(ReleaseChecks.SHALLOW_MESSAGE);
                return ExitCodes.ERROR_WRONG_INPUT;
            }

            var (releaseCommit, releaseName) = repo.Head.Tip.GetReleaseCommits().FirstOrDefault();

            if (releaseCommit is null)
            {
                Console.WriteImportant("No release commit has been found.");
                return ExitCodes.ERROR_WRONG_PLACE;
            }

            var releaseTag = repo.Tags.FirstOrDefault(
                t => t.FriendlyName.EqualsOrdinalIgnoreCase(releaseName));

            if (releaseTag is not null)
            {
                Console.WriteImportant(
                    $"There is nothing to tag, the last release is already tagged as '",
                    releaseName.ThemedHighlight(Console.Theme),
                    "'.");
                return ExitCodes.WARNING_NO_WORK_NEEDED;
            }

            if (releaseCommit.Id != repo.Head.Tip.Id)
            {
                if (Console.Console.IsInputRedirected || Console.Console.IsOutputRedirected)
                {
                    _output.WriteError("The release commit is not the last commit, so this command asks a question, and there is no terminal. Add --yes to tag the release commit and push the tag.");
                    return ExitCodes.ERROR_WRONG_INPUT;
                }

                Console.WriteLine("The release commit is not on the HEAD.");
                if (!Console.Confirm($"Do you want to tag the release commit {releaseCommit.Sha[0..7]} (y) or the current HEAD (n)"))
                {
                    releaseCommit = repo.Head.Tip;
                }

                Console.WriteLine("Description how to release with clean git history is available at https://bit.ly/36Lu13b.".ThemedLowlight(Console.Theme));
            }

#if !DEBUG || TESTING
            repo.Tags.Add(releaseName, releaseCommit);
#endif
            Console.WriteImportant($"The tag {releaseName} has been created at commit {releaseCommit.Sha[0..7]}.");
            Console.WriteLine("Now, you can execute: ".ThemedLowlight(Console.Theme), $"git push origin {releaseName}");
            return ExitCodes.SUCCESS;
        }
    }
}

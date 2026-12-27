using System.Collections.Generic;
using System.IO.Abstractions;
using System.Linq;
using System.Threading.Tasks;
using _42.CLI.Toolkit.Output;
using _42.Monorepo.Cli.Commands.Release;
using _42.Monorepo.Cli.Configuration;
using _42.Monorepo.Cli.Extensions;
using _42.Monorepo.Cli.Git;
using _42.Monorepo.Cli.Model;
using _42.Monorepo.Cli.Versioning;
using LibGit2Sharp;
using McMaster.Extensions.CommandLineUtils;
using Microsoft.Extensions.Options;

namespace _42.Monorepo.Cli.Commands.Update
{
    [Command(CommandNames.VERSION, Description = "Update version of a current location based on git history.")]
    public class UpdateVersionCommand : BaseSourceCommand
    {
        private readonly IFileSystem _fileSystem;
        private readonly IGitHistoryService _historyService;
        private readonly ReleaseOptions _options;

        public UpdateVersionCommand(
            IFileSystem fileSystem,
            IExtendedConsole console,
            ICommandContext context,
            IGitHistoryService historyService,
            IOptions<ReleaseOptions> configuration)
            : base(console, context)
        {
            _fileSystem = fileSystem;
            _historyService = historyService;
            _options = configuration.Value;
        }

        [Argument(0, Description = "A custom version to set.")]
        public string? Version { get; }

        // TODO: [P3] refactor this and use services
        protected override async Task<int> ExecuteAsync()
        {
            // Also an empty text is an answer, e.g. of a script with an empty variable, and it is no version.
            if (Version is not null)
            {
                return await SetVersionAsync(Version);
            }

            using var repo = new Repository(Context.Repository.Record.Path);
            var currentVersion = await Context.Item.TryGetDefinedVersionAsync() ?? new VersionTemplate(Constants.DEFAULT_INITIAL_VERSION);
            var versionFileFullPath = await Context.Item.TryGetVersionFilePathAsync() ?? _fileSystem.Path.Combine(Context.Repository.Record.Path, Constants.VERSION_FILE_NAME);
            var versionFileRepoPath = versionFileFullPath.GetRelativePath(Context.Repository.Record.Path);
            var newVersion = new VersionTemplate(currentVersion.Template, currentVersion.Version);

            var lastChangeInVersion = repo.Commits
                .QueryBy(versionFileRepoPath, new CommitFilter { SortBy = CommitSortStrategies.Topological })
                .FirstOrDefault();

            if (lastChangeInVersion == null)
            {
                Console.WriteImportant("There is no version history in the current location of the mono-repository.");
                return ExitCodes.WARNING_NO_WORK_NEEDED;
            }

            // As in a release, the changes of the repository are the ones of its sources.
            var historyRepoPath = Context.Item.Record.Type == RecordType.Repository
                ? Constants.SOURCE_DIRECTORY_NAME
                : Context.Item.Record.RepoRelativePath;
            var report = _historyService.GetHistory(repo, historyRepoPath, new Commit[] { lastChangeInVersion.Commit });
            var hasChanges = report.Changes.Count > 0;

            if (hasChanges)
            {
                var majorChangeTypeSet = new HashSet<string>(_options.Changes.Major);
                var minorChangeTypeSet = new HashSet<string>(_options.Changes.Minor);
                var patchChangeTypeSet = new HashSet<string>(_options.Changes.Patch);

                var majorChanges = report.Changes.Where(ch => ch.Message.IsBreakingChange || majorChangeTypeSet.Contains(ch.Message.Type)).ToList();
                var minorChanges = report.Changes.Where(ch => minorChangeTypeSet.Contains(ch.Message.Type)).ToList();
                var pathChanges = report.Changes.Where(ch => patchChangeTypeSet.Contains(ch.Message.Type)).ToList();

                var hasMajorChange = majorChanges.Count > 0;
                var hasMinorChange = minorChanges.Count > 0;
                var hasPatchChange = pathChanges.Count > 0;
                var someChanges = hasMajorChange || hasMinorChange || hasPatchChange;

                if (hasMajorChange)
                {
                    newVersion = VersionTemplate.CreateLike(currentVersion, currentVersion.Version.GetNextMajor());
                }
                else if (hasMinorChange)
                {
                    newVersion = VersionTemplate.CreateLike(currentVersion, currentVersion.Version.GetNextMinor());
                }
                else if (hasPatchChange)
                {
                    newVersion = VersionTemplate.CreateLike(currentVersion, currentVersion.Version.GetNextPatch());
                }

                if (someChanges)
                {
                    Console.WriteImportant("New version should be ", $"{newVersion.Template}".ThemedHighlight(Console.Theme));
                    Console.WriteLine();
                    Console.WriteHeader("Changes:");
                    var count = 0;

                    foreach (var change in report.Changes)
                    {
                        count++;
                        Console.WriteLine($"> {change.Message.GetFullRepresentation()}");

                        if (count >= 50)
                        {
                            Console.WriteLine("... and more".ThemedLowlight(Console.Theme));
                            break;
                        }
                    }
                }
                else
                {
                    Console.WriteImportant("There are no changes which should affect the version.");
                }
            }

            if (report.UnknownChanges.Count > 0)
            {
                Console.WriteLine();
                Console.WriteHeader("Unknown changes:");
                var count = 0;

                foreach (var unknownCommit in report.UnknownChanges)
                {
                    count++;
                    Console.WriteLine($"> {unknownCommit.MessageShort}");

                    if (count >= 50)
                    {
                        Console.WriteLine("... and more".ThemedLowlight(Console.Theme));
                        break;
                    }
                }
            }
            else if (!hasChanges)
            {
                Console.WriteImportant($"There are no changes in current version '{currentVersion.Template}'.");
            }

            Console.WriteLine();

            if (Console.Confirm($"Do you want to update '{versionFileRepoPath}' version file"))
            {
                newVersion = Console.AskForVersionTemplate("What is the final version", newVersion);
                ReleaseHelper.UpdateVersionFile(newVersion.Template, versionFileFullPath, _fileSystem);
            }

            return ExitCodes.SUCCESS;
        }

        private async Task<int> SetVersionAsync(string versionText)
        {
            if (!VersionTemplate.TryParse(versionText, out var newVersion))
            {
                Console.WriteInvalidVersion(versionText);
                return ExitCodes.ERROR_WRONG_INPUT;
            }

            var versionFileFullPath = await Context.Item.TryGetVersionFilePathAsync();

            if (versionFileFullPath is null)
            {
                Console.WriteImportant("There is no version file in the current location of the mono-repository.");
                return ExitCodes.WARNING_NO_WORK_NEEDED;
            }

            var currentText = ReleaseHelper.ReadVersionText(versionFileFullPath, _fileSystem);

            if (string.IsNullOrEmpty(currentText))
            {
                currentText = (await Context.Item.TryGetDefinedVersionAsync())?.Template ?? "unknown";
            }

            var versionFileRepoPath = versionFileFullPath.GetRelativePath(Context.Repository.Record.Path);

            Console.WriteImportant(
                "New version will be ",
                newVersion.Template.ThemedHighlight(Console.Theme),
                $" (currently {currentText})".ThemedLowlight(Console.Theme));
            Console.WriteLine();

            if (Console.Confirm($"Do you want to update '{versionFileRepoPath}' version file"))
            {
                ReleaseHelper.UpdateVersionFile(newVersion.Template, versionFileFullPath, _fileSystem);
            }

            return ExitCodes.SUCCESS;
        }
    }
}

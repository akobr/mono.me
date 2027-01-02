using System;
using System.Collections.Generic;
using System.IO.Abstractions;
using System.Linq;
using System.Threading.Tasks;
using _42.CLI.Toolkit.Output;
using _42.Monorepo.Cli.Commands.Release.Unattended;
using _42.Monorepo.Cli.Configuration;
using _42.Monorepo.Cli.ConventionalCommits;
using _42.Monorepo.Cli.Extensions;
using _42.Monorepo.Cli.Model;
using _42.Monorepo.Cli.Model.Items;
using _42.Monorepo.Cli.Operations;
using _42.Monorepo.Cli.Triggers.Output;
using _42.Monorepo.Cli.Triggers.Planning;
using _42.Monorepo.Cli.Versioning;
using LibGit2Sharp;
using McMaster.Extensions.CommandLineUtils;
using Microsoft.Extensions.Options;
using Semver;
using Sharprompt;

namespace _42.Monorepo.Cli.Commands.Release
{
    [Command(CommandNames.RELEASE, "r", Description = "Create new release of a current location.")]
    [Subcommand(typeof(TagCommand))]
    public class ReleaseCommand : BaseSourceCommand
    {
        private const string DEFAULT_REMOTE = "origin";

        private readonly IFileSystem _fileSystem;
        private readonly IGitRepositoryService _repositoryService;
        private readonly ReleaseHistory _history;
        private readonly UnattendedRelease _unattendedRelease;
        private readonly PlainOutput _output;
        private readonly ReleaseOptions _options;

        public ReleaseCommand(
            IFileSystem fileSystem,
            IExtendedConsole console,
            ICommandContext context,
            IGitRepositoryService repositoryService,
            ReleaseHistory history,
            UnattendedRelease unattendedRelease,
            PlainOutput output,
            IOptions<ReleaseOptions> configuration)
            : base(console, context)
        {
            _fileSystem = fileSystem;
            _repositoryService = repositoryService;
            _history = history;
            _unattendedRelease = unattendedRelease;
            _output = output;
            _options = configuration.Value;
        }

        [Option("-y|--yes", CommandOptionType.NoValue, Description = "Ask nothing, and release. Ends with an error when an answer is missing.")]
        public bool IsConfirmed { get; set; }

        [Option("-n|--dry-run", CommandOptionType.NoValue, Description = "Ask nothing. Check everything and show the release, but change nothing.")]
        public bool IsDryRun { get; set; }

        [Option("--version <VERSION>", CommandOptionType.SingleValue, Description = "Release this version, also when nothing important has changed.")]
        public string? Version { get; set; }

        [Option("--publish <HOW>", CommandOptionType.SingleValue, Description = "With --yes or --dry-run: 'push' the commit and the tag to the current branch (default), open a pull request ('pr'), or only create a local 'branch'.")]
        public string? Publishing { get; set; }

        [Option("--remote <NAME>", CommandOptionType.SingleValue, Description = "With --yes or --dry-run: the remote to push to, by default 'origin'.")]
        public string? Remote { get; set; }

        private bool IsUnattended => IsConfirmed || IsDryRun;

        // Before the base, which writes its message in a way that needs a console.
        protected override async Task<int?> ExecutePreconditionsAsync()
        {
            Context.TryFailedIfInvalid();

            if (IsUnattended)
            {
                return null;
            }

            if (GetReasonAgainstQuestions() is not { } reason)
            {
                return await base.ExecutePreconditionsAsync();
            }

            _output.WriteError(reason);
            return ExitCodes.ERROR_WRONG_INPUT;
        }

        protected override async Task<int> ExecuteAsync()
        {
            VersionTemplate? requestedVersion = null;

            if (Version is not null && !VersionTemplate.TryParse(Version, out requestedVersion))
            {
                _output.WriteError(VersionText.GetInvalidMessage(Version));
                return ExitCodes.ERROR_WRONG_INPUT;
            }

            if (ParsePublishing(Publishing) is not { } publishing)
            {
                _output.WriteError($"'{Publishing}' is not a value of --publish. Use push, pr or branch.");
                return ExitCodes.ERROR_WRONG_INPUT;
            }

            return IsUnattended
                ? await _unattendedRelease.ExecuteAsync(new(requestedVersion, publishing, Remote ?? DEFAULT_REMOTE, IsDryRun))
                : await ExecuteWithQuestionsAsync(requestedVersion);
        }

        // An enum as the option would take numbers, 'push,pr' and an empty text too. The last one comes from an empty variable of a
        // pipeline, and it would push.
        private static ReleasePublishing? ParsePublishing(string? name)
        {
            return name?.ToLowerInvariant() switch
            {
                null or "push" => ReleasePublishing.Push,
                "pr" => ReleasePublishing.Pr,
                "branch" => ReleasePublishing.Branch,
                _ => null,
            };
        }

        /// <returns>The message, or null when the questions can be asked.</returns>
        private string? GetReasonAgainstQuestions()
        {
            if (Publishing is not null || Remote is not null)
            {
                return "--publish and --remote are only for a release without questions. Add --yes, or --dry-run to see what would happen.";
            }

            return Console.Console.IsInputRedirected || Console.Console.IsOutputRedirected
                ? "This command asks questions, and there is no terminal. Add --yes to release without them, or --dry-run to see what would happen."
                : null;
        }

        private async Task<int> ExecuteWithQuestionsAsync(VersionTemplate? requestedVersion)
        {
            var item = Context.Item;
            var originalItem = item;
            var record = item.Record;
            var originalRecord = record;
            var identifier = record.Identifier.Humanized;
            var originalIdentifier = record.Identifier.Humanized;
            var versionFilePath = await item.TryGetVersionFilePathAsync();
            var exactVersions = await item.GetExactVersionsAsync();

            if (string.IsNullOrEmpty(versionFilePath))
            {
                Console.WriteImportant("There is nothing releasable on current position of the mono-repository.");
                return ExitCodes.WARNING_NO_WORK_NEEDED;
            }

            var versionFolder = _fileSystem.Path.GetDirectoryName(versionFilePath);

            while (!record.Path.EqualsOrdinalIgnoreCase(versionFolder))
            {
                item = item.Parent;

                if (item == null)
                {
                    Console.WriteImportant("There is nothing releasable on current position of the mono-repository.");
                    return ExitCodes.WARNING_NO_WORK_NEEDED;
                }

                record = item.Record;
                identifier = record.Identifier.Humanized;
            }

            if (item != originalItem)
            {
                Console.WriteImportant(
                    $"{originalRecord.GetTypeAsString()} ",
                    originalIdentifier.ThemedHighlight(Console.Theme),
                    " is not releasable by its own");
                Console.WriteLine("It can be released as part of ".ThemedLowlight(Console.Theme), identifier.ThemedHighlight(Console.Theme));
                if (!Console.Confirm($"Do you want to proceed with release of {identifier}", true))
                {
                    return ExitCodes.WARNING_ABORTED;
                }

                Console.WriteLine();
            }

            Console.WriteHeader($"Release for {record.GetTypeAsString().ToLowerInvariant()} ", record.Name.ThemedHighlight(Console.Theme));

            using var repo = _repositoryService.BuildRepository();
            Console.WriteLine("In branch ", repo.Head.FriendlyName.ThemedHighlight(Console.Theme));
            Console.WriteLine("The current version is ", exactVersions.PackageVersion.ToString().ThemedHighlight(Console.Theme));

            if (!_history.IsOnReleaseBranch(repo))
            {
                Console.WriteLine();
                Console.WriteImportant("Current branch is not marked as releasable");
                if (!Console.Confirm("Do you want to proceed anyway", false))
                {
                    return ExitCodes.WARNING_ABORTED;
                }

                Console.WriteLine();
            }

            var allReleases = await item.GetAllReleasesAsync();
            var targetedRepoFolderPath = record.Type == RecordType.Repository
                ? Constants.SOURCE_DIRECTORY_NAME
                : record.Path.GetRelativePath(Context.Repository.Record.Path);
            var basis = _history.Read(repo, allReleases, targetedRepoFolderPath);
            var highestRelease = allReleases.Count > 0 ? allReleases[0] : null;
            var lastRelease = basis.LastRelease;

            if (allReleases.Count > 1)
            {
                Console.WriteLine($"There is already {allReleases.Count} releases and the latest is {highestRelease?.Version}".ThemedLowlight(Console.Theme));
            }
            else if (allReleases.Count == 1)
            {
                Console.WriteLine($"There is just one release with version {highestRelease?.Version}".ThemedLowlight(Console.Theme));
            }
            else
            {
                Console.WriteLine("There is no release yet.".ThemedLowlight(Console.Theme));
            }

            if (highestRelease != lastRelease)
            {
                Console.WriteImportant($"The prerelease {highestRelease?.Version} is not in the history of this branch, so it does not count.");
            }

            Console.WriteLine();

            var changes = basis.Changes;
            var changesSinceStable = basis.ChangesSinceStable;

            // The final version of a prerelease is a new release, also when nothing has changed since the prerelease.
            if (changesSinceStable.IsEmpty && requestedVersion is null)
            {
                Console.WriteImportant("No changes have been detected, there is nothing to release.");
                return ExitCodes.WARNING_NO_WORK_NEEDED;
            }

            var definedVersion = await item.TryGetDefinedVersionAsync();
            VersionTemplate newVersion;
            VersionTemplate? offeredVersion = null;

            if (requestedVersion is not null)
            {
                newVersion = requestedVersion;
            }
            else if (lastRelease is null)
            {
                Console.WriteImportant("This is the first release.");
                newVersion = Console.AskForVersionTemplate("What should be the first version", Constants.DEFAULT_INITIAL_VERSION);
                Console.WriteLine();
            }
            else if (basis.IsAfterPrerelease)
            {
                var lastStableVersion = basis.LastStableRelease?.Version;
                newVersion = VersionTemplate.CreateLike(
                    definedVersion,
                    lastRelease.Version.GetNextStable(lastStableVersion, changesSinceStable.Greatest));
                ShowVersionAfterPrerelease(lastRelease.Version, lastStableVersion, newVersion.Version);
            }
            else
            {
                newVersion = VersionTemplate.CreateLike(definedVersion, lastRelease.Version.GetNext(changes.Greatest));

                if (changes.Greatest is ReleaseChange.None)
                {
                    Console.WriteImportant(changes.Unknown.Count > 0
                        ? $"There are only unknown changes [{changes.Unknown.Count}]"
                        : "There are no changes which should affect the version.");
                    if (!Console.Confirm("Do you want to proceed with the release"))
                    {
                        return ExitCodes.WARNING_ABORTED;
                    }

                    // The previous version is already released, so the next patch is offered.
                    offeredVersion = newVersion;
                    newVersion = Console.AskForVersionTemplate("Please provide the version", offeredVersion);
                    Console.WriteLine();
                }
            }

            offeredVersion ??= newVersion;
            var preview = new ReleasePreview
            {
                ItemName = item.Record.GetHierarchicalName(),
                VersionDefinition = newVersion,
                CurrentVersion = exactVersions.PackageVersion,
                DefinedVersionText = ReleaseHelper.ReadVersionText(versionFilePath, _fileSystem) ?? definedVersion?.Template,
                VersionFileFullPath = versionFilePath,
                PreviousRelease = lastRelease,
                ChangesSinceLastRelease = changes,
                ChangesSinceStableRelease = changesSinceStable,
            };

            if (record.Type != RecordType.Project)
            {
                var projects = ((ICompositionOfProjects)item).GetAllProjects().ToList();
                var listOfReleases = new List<(string Project, SemVersion Version)>();

                foreach (var project in projects)
                {
                    var projectVersionFile = await project.TryGetVersionFilePathAsync();
                    if (!versionFilePath.EqualsOrdinalIgnoreCase(projectVersionFile))
                    {
                        continue;
                    }

                    var projectIdentifier = project.Record.GetHierarchicalName();
                    var projectVersion = (await project.GetExactVersionsAsync()).PackageVersion;
                    listOfReleases.Add((projectIdentifier, projectVersion));
                }

                preview.ProjectsToRelease = listOfReleases;
            }

            ShowReleasePreview(preview);

            while (true)
            {
                // Another version can have other changes.
                var possibleUserOptions = new List<string> { "show release notes", "change version", "release it!", "abort" };
                if (preview.Changes.Unknown.Count > 0)
                {
                    possibleUserOptions.Insert(0, "show unknown changes");
                }

                Console.WriteLine();
                var userOption = Console.Select(new SelectOptions<string>
                {
                    Items = possibleUserOptions,
                    Message = "Please pick what to do next",
                    DefaultValue = "show release notes",
                });

                switch (userOption)
                {
                    case "show unknown changes":
                        ShowUnknownChanges(preview.Changes.Unknown);
                        break;

                    case "show release notes":
                        ShowReleaseNotes(preview);
                        break;

                    case "change version":
                        ChangeVersion(preview, offeredVersion);
                        ShowReleasePreview(preview);
                        break;

                    case "release it!":
                        await ProcessReleaseAsync(preview);
                        return ExitCodes.SUCCESS;

                    default:
                        Console.WriteImportant("The release has been aborted.");
                        return ExitCodes.WARNING_ABORTED;
                }
            }
        }

        private void ShowVersionAfterPrerelease(SemVersion prerelease, SemVersion? lastStable, SemVersion offeredVersion)
        {
            var finalVersion = prerelease.WithoutPrereleaseOrMetadata();

            if (offeredVersion == finalVersion)
            {
                var start = lastStable?.ToString() ?? "the beginning";
                Console.WriteImportant($"The last release {prerelease} is a prerelease, so its final version {finalVersion} is offered. It has all changes since {start}.");
            }
            else
            {
                Console.WriteImportant($"The last release {prerelease} is a prerelease, but the changes since {lastStable} need a higher version than {finalVersion}.");
            }

            Console.WriteLine("Pick 'change version' to release another prerelease.".ThemedLowlight(Console.Theme));
            Console.WriteLine();
        }

        private async Task ProcessReleaseAsync(ReleasePreview preview)
        {
            Console.WriteLine();
            var inBranch = Console.Confirm("Should I automatically prepare a commit and a new branch", true);

            Console.WriteLine();

            if (preview.IsVersionFileOutdated)
            {
                ReleaseHelper.UpdateVersionFile(preview.VersionDefinition.Template, preview.VersionFileFullPath, _fileSystem);
                var versionFileRepoPath = preview.VersionFileFullPath.GetRelativePath(Context.Repository.Record.Path);
                Console.WriteLine($"Version: {versionFileRepoPath}");
            }

            var releaseNotes = ReleaseHelper.BuildReleaseNotes(preview);
            var releaseNotesFullPath = _fileSystem.Path.Combine(Context.Repository.Record.Path, preview.NotesRepoPath);
            var releaseNotesDirectory = _fileSystem.Path.GetDirectoryName(releaseNotesFullPath)!;
            _fileSystem.Directory.CreateDirectory(releaseNotesDirectory);
            await _fileSystem.File.WriteAllTextAsync(releaseNotesFullPath, releaseNotes.ToString());

            Console.WriteLine($"Notes:   {preview.NotesRepoPath}");

            if (inBranch)
            {
                if (PrepareInGit(preview))
                {
                    Console.WriteLine($"Branch:  {preview.Branch}");
                    Console.WriteLine("...the branch is ready and checked out.".ThemedLowlight(Console.Theme));
                }

                return;
            }

            Console.WriteLine();
            Console.WriteLine("Don't forget to create the tag after a merge:");
            Console.WriteLine($"    {preview.Tag}".ThemedHighlight(Console.Theme));
            Console.WriteLine();
        }

        private bool PrepareInGit(ReleasePreview preview)
        {
            using var repository = _repositoryService.BuildRepository();
            var statuses = repository.RetrieveStatus();

            if (statuses.Staged.Any())
            {
                Console.WriteImportant("There are already files in the staging area, please do the changes manually.");
                return false;
            }

#if !DEBUG || TESTING
            var branch = repository.CreateBranch(preview.Branch);
            LibGit2Sharp.Commands.Checkout(repository, branch);

            // Also a file that this release did not change: 'update version' can have written it without a commit.
            var versionFileRepoPath = preview.VersionFileFullPath.GetRelativePath(Context.Repository.Record.Path);
            LibGit2Sharp.Commands.Stage(repository, versionFileRepoPath);
            LibGit2Sharp.Commands.Stage(repository, preview.NotesRepoPath);

            var gitConfig = repository.Config;
            var signature = gitConfig.BuildSignature(DateTimeOffset.Now);
            repository.Commit(ReleaseCommit.CreateMessage(preview.Tag), signature, signature);
#endif
            return true;
        }

        private void ChangeVersion(ReleasePreview preview, VersionTemplate offeredVersion)
        {
            var newVersion = Console.AskForVersionTemplate("Please provide new version", preview.VersionDefinition);

            // Back at the first offer after another version: '1.0' stands for the same 1.0.4 again.
            if (newVersion.Template == offeredVersion.Template)
            {
                newVersion = offeredVersion;
            }

            preview.VersionDefinition = newVersion;

            Console.WriteLine();
            Console.WriteImportant("Version has been changed to: ", preview.VersionDefinition.Template.ThemedHighlight(Console.Theme));
            Console.WriteLine();
        }

        private void ShowReleaseNotes(ReleasePreview preview)
        {
            var markdownBuilder = ReleaseHelper.BuildReleaseNotes(preview);

            Console.WriteLine();
            System.Console.WriteLine(markdownBuilder.ToString());
        }

        private void ShowReleasePreview(ReleasePreview preview)
        {
            Console.WriteHeader("Release preview");
            Console.WriteLine(
                "Version: ",
                preview.VersionDefinition.Template.ThemedHighlight(Console.Theme),
                $" ({preview.VersionDefinition.Version})".ThemedLowlight(Console.Theme));
            Console.WriteLine($"Tag:     {preview.Tag}");

            if (_options.CreateReleaseBranch)
            {
                Console.WriteLine($"Branch:  {preview.Branch}");
            }

            Console.WriteLine($"Notes:   {preview.NotesRepoPath}");

            if (preview.IsVersionFileOutdated)
            {
                Console.WriteImportant("Version.json file needs to be updated as part of the release.");
            }

            if (preview.ProjectsToRelease.Count > 0)
            {
                Console.WriteLine();
                Console.WriteHeader("Released projects");
                var pRoot = new Composition(preview.Tag);

                if (preview.CurrentVersion != preview.VersionDefinition.Version)
                {
                    pRoot.Children.AddRange(preview.ProjectsToRelease.Select(p => new Composition($"{p.Project}/v.{preview.VersionDefinition.Version}")));
                }
                else
                {
                    pRoot.Children.AddRange(preview.ProjectsToRelease.Select(p => new Composition($"{p.Project}/v.{p.Version}")));
                }

                Console.WriteTree(pRoot, n => n);
            }

            Console.WriteLine();
            Console.WriteHeader("Change list");
            var changes = preview.Changes;
            var root = new Composition(preview.VersionDefinition.Version.ToString());
            root.Children.Add(BuildChangeNode("major (breaking changes)", changes.Major));
            root.Children.Add(BuildChangeNode("minor (new features)", changes.Minor));
            root.Children.Add(BuildChangeNode("patch (code changes)", changes.Patch));

            if (changes.Unknown.Count > 0)
            {
                root.Children.Add(new[] { "unknown ", $"(danger changes) [{changes.Unknown.Count}]".Highlight() });
            }

            root.Children.Add(BuildChangeNode("harmless (other changes)", changes.Harmless));
            Console.WriteTree(root, s => s);

            // A version that was typed or comes from --version can be empty. A calculated one always has a change.
            if (changes.IsEmpty)
            {
                Console.WriteLine();
                Console.WriteImportant($"There are no changes since {preview.PreviousRelease?.Version}.");
            }
        }

        private void ShowUnknownChanges(IEnumerable<Commit> unknownCommits)
        {
            var count = 0;

            foreach (var commit in unknownCommits)
            {
                Console.WriteLine();
                Console.WriteLine(commit.MessageShort);
                Console.WriteLine(commit.Sha.ThemedLowlight(Console.Theme));

                if (++count > 20)
                {
                    Console.WriteLine("⁞");
                    break;
                }
            }
        }

        private static Composition BuildChangeNode(string changeTitle, IReadOnlyCollection<IConventionalMessage> affectedChanges)
        {
            var node = new Composition($"{changeTitle} [{affectedChanges.Count}]");
            var countMap = new Dictionary<string, int>();

            foreach (var change in affectedChanges)
            {
                countMap.TryGetValue(change.Type, out var count);
                countMap[change.Type] = count + 1;
            }

            foreach (var (key, value) in countMap)
            {
                node.Children.Add($"{key} [{value}]");
            }

            return node;
        }
    }
}

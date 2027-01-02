using System;
using System.Collections.Generic;
using System.IO.Abstractions;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using _42.CLI.Toolkit.Output;
using _42.Monorepo.Cli.Configuration;
using _42.Monorepo.Cli.ConventionalCommits;
using _42.Monorepo.Cli.Extensions;
using _42.Monorepo.Cli.Git;
using _42.Monorepo.Cli.Model;
using _42.Monorepo.Cli.Model.Items;
using _42.Monorepo.Cli.Operations;
using _42.Monorepo.Cli.Triggers.Output;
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
        private const int MAX_SHOWN_STAGED_CHANGES = 20;

        private readonly IFileSystem _fileSystem;
        private readonly IGitRepositoryService _repositoryService;
        private readonly IGitHistoryService _historyService;
        private readonly ReleaseOptions _options;

        public ReleaseCommand(
            IFileSystem fileSystem,
            IExtendedConsole console,
            ICommandContext context,
            IGitRepositoryService repositoryService,
            IGitHistoryService historyService,
            IOptions<ReleaseOptions> configuration)
            : base(console, context)
        {
            _fileSystem = fileSystem;
            _repositoryService = repositoryService;
            _historyService = historyService;
            _options = configuration.Value;
        }

        protected override async Task<int> ExecuteAsync()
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

            var isReleaseBranch = _options.Branches.Any(bt => Regex.IsMatch(repo.Head.CanonicalName, bt, RegexOptions.Singleline));

            if (!isReleaseBranch)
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
            var releases = GetReleasesToCountFrom(repo, allReleases);
            var highestRelease = allReleases.Count > 0 ? allReleases[0] : null;
            var lastRelease = releases.Count > 0 ? releases[0] : null;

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

            var targetedRepoFolderPath = record.Type == RecordType.Repository
                ? Constants.SOURCE_DIRECTORY_NAME
                : record.Path.GetRelativePath(Context.Repository.Record.Path);
            var isAfterPrerelease = lastRelease?.Version.IsPrerelease ?? false;
            var stableReleases = releases.Where(r => !r.Version.IsPrerelease).ToList();

            // Only from the stable releases: a beta can be merged after them, and its changes are not released yet.
            var changesSinceStable = GetChangesSince(stableReleases, targetedRepoFolderPath);
            var changes = isAfterPrerelease
                ? GetChangesSince(releases, targetedRepoFolderPath)
                : changesSinceStable;

            // The final version of a prerelease is a new release, also when nothing has changed since the prerelease.
            if (changesSinceStable.IsEmpty)
            {
                Console.WriteImportant("No changes have been detected, the release is aborted.");
                return ExitCodes.WARNING_ABORTED;
            }

            var definedVersion = await item.TryGetDefinedVersionAsync();
            VersionTemplate newVersion;
            VersionTemplate? offeredVersion = null;

            if (lastRelease is null)
            {
                Console.WriteImportant("This is the first release.");
                newVersion = Console.AskForVersionTemplate("What should be the first version", Constants.DEFAULT_INITIAL_VERSION);
                Console.WriteLine();
            }
            else if (isAfterPrerelease)
            {
                var lastStableVersion = stableReleases.FirstOrDefault()?.Version;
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
            var hierarchicalName = item.Record.GetHierarchicalName();

            var preview = new ReleasePreview
            {
                VersionDefinition = newVersion,
                CurrentVersion = exactVersions.PackageVersion,
                DefinedVersionText = ReleaseHelper.ReadVersionText(versionFilePath, _fileSystem) ?? definedVersion?.Template,
                VersionFileFullPath = versionFilePath,
                PreviousRelease = lastRelease,
                Tag = hierarchicalName is "." ? $"v.{newVersion.Version}" : $"{hierarchicalName}/v.{newVersion.Version}",
                Branch = hierarchicalName is "." ? $"release/v.{newVersion.Version}" : $"release/{hierarchicalName}/v.{newVersion.Version}",
                NotesRepoPath = hierarchicalName is "." ? $"docs/release-notes/{newVersion.Version}.md" : $"docs/{hierarchicalName}/release-notes/{newVersion.Version}.md",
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
                        ChangeVersion(preview, item, offeredVersion);
                        ShowReleasePreview(preview);
                        break;

                    case "release it!":
                        return await ProcessReleaseAsync(preview);

                    default:
                        Console.WriteImportant("The release has been aborted.");
                        return ExitCodes.WARNING_ABORTED;
                }
            }
        }

        /// <summary>
        /// Gets the releases without the prereleases of other branches. The final version of such a prerelease
        /// would be released without its changes. A stable release counts from any branch.
        /// </summary>
        private static IReadOnlyList<IRelease> GetReleasesToCountFrom(LibGit2Sharp.IRepository repo, IReadOnlyList<IRelease> releases)
        {
            var prereleaseCommits = releases
                .Where(r => r.Version.IsPrerelease)
                .Select(r => r.CommitId)
                .ToHashSet();

            if (prereleaseCommits.Count < 1)
            {
                return releases;
            }

            // Without ExcludeReachableFrom, which can miss a commit when another one has an older date than its parent.
            var commitsOfThisBranch = repo.Commits
                .QueryBy(new CommitFilter { IncludeReachableFrom = repo.Head.Tip, SortBy = CommitSortStrategies.None })
                .Select(c => c.Id)
                .Where(prereleaseCommits.Contains)
                .Take(prereleaseCommits.Count)
                .ToHashSet();

            return releases
                .Where(r => !r.Version.IsPrerelease || commitsOfThisBranch.Contains(r.CommitId))
                .ToList();
        }

        private ReleaseChanges GetChangesSince(IEnumerable<IRelease> releases, string targetedRepoFolderPath)
        {
            var report = _historyService.GetHistory(targetedRepoFolderPath, releases.Select(r => r.CommitId));
            return new ReleaseChanges(report, _options.Changes);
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

        private async Task<int> ProcessReleaseAsync(ReleasePreview preview)
        {
            Console.WriteLine();
            var inBranch = Console.Confirm("Should I automatically prepare a commit and a new branch", true);

            Console.WriteLine();

            // Before the first file is written, so a release that stops here changes nothing.
            if (inBranch && !CanCommit())
            {
                return ExitCodes.WARNING_ABORTED;
            }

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
                PrepareInGit(preview);
                Console.WriteLine($"Branch:  {preview.Branch}");
                Console.WriteLine("...the branch is ready and checked out.".ThemedLowlight(Console.Theme));
                return ExitCodes.SUCCESS;
            }

            Console.WriteLine();
            Console.WriteLine("Don't forget to create the tag after a merge:");
            Console.WriteLine($"    {preview.Tag}".ThemedHighlight(Console.Theme));
            Console.WriteLine();
            return ExitCodes.SUCCESS;
        }

        private bool CanCommit()
        {
            using var repository = _repositoryService.BuildRepository();
            var changes = StagedChange.ReadAll(repository);
            var operation = repository.Info.CurrentOperation;

            // After 'git commit' or 'git reset' in a conflict LibGit2Sharp sees no operation, but the next commits of a cherry-pick wait.
            var hasWaitingCommits = _fileSystem.Directory.Exists(_fileSystem.Path.Combine(repository.Info.Path, "sequencer"));

            // The commit would end the operation: a merge counts as done without the changes of the other branch, and a rebase
            // forgets its other commits. A bisect only loses its log, and git lets you switch the branch during a bisect too.
            if (operation is not (CurrentOperation.None or CurrentOperation.Bisect) || hasWaitingCommits)
            {
                Console.WriteImportant("A merge, a rebase or another git operation is in progress.");
                Console.WriteLine("The release commit would end it, so nothing has been changed.");
                Console.WriteLine("Finish or abort it, 'git status' shows how. Then start the release again.");

                // Git finishes such a merge without a question.
                if (operation is CurrentOperation.Merge && changes.Count < 1)
                {
                    Console.WriteLine("If you have unstaged its files, stage them again first, or they get lost.");
                }

                return false;
            }

            // A commit takes all staged changes, so the release commit would have more than the release.
            if (changes.Count < 1)
            {
                return true;
            }

            Console.WriteImportant("Other changes are staged, and they would get into the release commit:");

            foreach (var change in changes.Take(MAX_SHOWN_STAGED_CHANGES))
            {
                // Plain text: the layout of the console would break a long path into several lines.
                Console.Console.Out.WriteLine(LogText.EscapeControls($"    {change.Kind + ":",-13} {change.Path}"));
            }

            if (changes.Count > MAX_SHOWN_STAGED_CHANGES)
            {
                Console.WriteLine($"  ... and {changes.Count - MAX_SHOWN_STAGED_CHANGES} more");
            }

            Console.WriteLine("Nothing has been changed.");
            Console.WriteLine("Commit or unstage them, then start the release again.");
            return false;
        }

        private void PrepareInGit(ReleasePreview preview)
        {
#if !DEBUG || TESTING
            using var repository = _repositoryService.BuildRepository();
            var branch = repository.CreateBranch(preview.Branch);
            LibGit2Sharp.Commands.Checkout(repository, branch);

            // Also a file that this release did not change: 'update version' can have written it without a commit.
            var versionFileRepoPath = preview.VersionFileFullPath.GetRelativePath(Context.Repository.Record.Path);
            LibGit2Sharp.Commands.Stage(repository, versionFileRepoPath);
            LibGit2Sharp.Commands.Stage(repository, preview.NotesRepoPath);

            var gitConfig = repository.Config;
            var signature = gitConfig.BuildSignature(DateTimeOffset.Now);
            repository.Commit($"release: release of {preview.Tag}", signature, signature);
#endif
        }

        private void ChangeVersion(ReleasePreview preview, IItem item, VersionTemplate offeredVersion)
        {
            var newVersion = Console.AskForVersionTemplate("Please provide new version", preview.VersionDefinition);

            // Back at the first offer after another version: '1.0' stands for the same 1.0.4 again.
            if (newVersion.Template == offeredVersion.Template)
            {
                newVersion = offeredVersion;
            }

            var hierarchicalName = item.Record.GetHierarchicalName();

            preview.VersionDefinition = newVersion;
            preview.Tag = hierarchicalName is "." ? $"v.{newVersion.Version}" : $"{hierarchicalName}/v.{newVersion.Version}";
            preview.Branch = hierarchicalName is "." ? $"release/v.{newVersion.Version}" : $"release/{hierarchicalName}/v.{newVersion.Version}";
            preview.NotesRepoPath = hierarchicalName is "." ? $"docs/release-notes/{newVersion.Version}.md" : $"docs/{hierarchicalName}/release-notes/{newVersion.Version}.md";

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

            // Only a typed prerelease can be empty, a stable version always has a change.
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

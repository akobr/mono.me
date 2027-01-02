using System;
using System.Collections.Generic;
using _42.Monorepo.Cli.Model;
using _42.Monorepo.Cli.Versioning;
using Semver;

namespace _42.Monorepo.Cli.Commands.Release
{
    public class ReleasePreview
    {
        private const string ROOT_NAME = ".";

        /// <summary>
        /// Gets or sets the name of the released item, such as 'Shop/Api', or '.' for the whole repository.
        /// </summary>
        public string ItemName { get; set; } = ROOT_NAME;

        public VersionTemplate VersionDefinition { get; set; } = new("1.0");

        public string Tag => $"{GetTagPrefix(ItemName)}{VersionDefinition.Version}";

        public string Branch => $"release/{Tag}";

        public string NotesRepoPath => ItemName is ROOT_NAME
            ? $"docs/release-notes/{VersionDefinition.Version}.md"
            : $"docs/{ItemName}/release-notes/{VersionDefinition.Version}.md";

        public IRelease? PreviousRelease { get; set; }

        public SemVersion CurrentVersion { get; set; } = new(1);

        /// <summary>
        /// Gets or sets the text of the version in version.json now, or of the one that the file inherits.
        /// </summary>
        public string? DefinedVersionText { get; set; }

        /// <summary>
        /// Gets a value indicating whether version.json needs another text. The current version cannot tell,
        /// because git can count 1.0.2 for the text '1.0'.
        /// </summary>
        public bool IsVersionFileOutdated => DefinedVersionText != VersionDefinition.Template;

        public string VersionFileFullPath { get; set; } = string.Empty;

        public IReadOnlyList<(string Project, SemVersion Version)> ProjectsToRelease { get; set; } = Array.Empty<(string, SemVersion)>();

        public ReleaseChanges ChangesSinceLastRelease { get; set; } = ReleaseChanges.Empty;

        /// <summary>
        /// Gets or sets the changes for a stable version. After a prerelease they include the ones of all prereleases
        /// since the last stable release, otherwise they are the changes since the last release.
        /// </summary>
        public ReleaseChanges ChangesSinceStableRelease { get; set; } = ReleaseChanges.Empty;

        /// <summary>
        /// Gets the changes of the version in this preview.
        /// </summary>
        public ReleaseChanges Changes => VersionDefinition.Version.IsPrerelease
            ? ChangesSinceLastRelease
            : ChangesSinceStableRelease;

        /// <summary>
        /// Gets what the tags of all releases of an item start with.
        /// </summary>
        public static string GetTagPrefix(string itemName)
        {
            return itemName is ROOT_NAME ? "v." : $"{itemName}/v.";
        }
    }
}

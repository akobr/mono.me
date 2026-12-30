using System;
using System.IO;
using System.IO.Abstractions;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using _42.Monorepo.Cli.ConventionalCommits;
using _42.Monorepo.Texo.Core.Markdown.Builder;

namespace _42.Monorepo.Cli.Commands.Release
{
    public static class ReleaseHelper
    {
        private static readonly JsonDocumentOptions _versionFileOptions = new()
        {
            CommentHandling = JsonCommentHandling.Skip,
            AllowTrailingCommas = true,
        };

        /// <summary>
        /// Reads the version as it is written in the file, also when it is no version for the tool, such as '1.0-beta.{height}'.
        /// </summary>
        /// <returns>The text, empty for an unreadable file, or null when the file leaves the version to a parent.</returns>
        public static string? ReadVersionText(string versionFilePath, IFileSystem fileSystem)
        {
            using var versionFileStream = fileSystem.FileStream.New(versionFilePath, FileMode.Open, FileAccess.Read);

            try
            {
                using var document = JsonDocument.Parse(versionFileStream, _versionFileOptions);
                return document.RootElement.TryGetProperty(Constants.VERSION_PROPERTY_NAME, out var version)
                    ? version.ToString()
                    : null;
            }
            catch (JsonException)
            {
                return string.Empty;
            }
        }

        public static bool UpdateVersionFile(string version, string versionFilePath, IFileSystem fileSystem)
        {
            JsonNode? versionNode;
            using (var versionFileStream = fileSystem.FileStream.New(versionFilePath, FileMode.Open, FileAccess.Read))
            {
                versionNode = JsonNode.Parse(versionFileStream, documentOptions: _versionFileOptions);
            }

            if (versionNode is null)
            {
                return false;
            }

            var rootObject = versionNode.AsObject();

            // Nothing to write: a file that is written again loses its comments.
            if (rootObject[Constants.VERSION_PROPERTY_NAME] is JsonValue currentVersion
                && currentVersion.TryGetValue(out string? currentText)
                && currentText == version)
            {
                return true;
            }

            rootObject[Constants.VERSION_PROPERTY_NAME] = version;

            using (var versionFileStream = fileSystem.FileStream.New(versionFilePath, FileMode.Create, FileAccess.Write))
            {
                using (var writer = new Utf8JsonWriter(versionFileStream, new JsonWriterOptions() { Indented = true }))
                {
                    versionNode.WriteTo(writer, new JsonSerializerOptions { WriteIndented = true });
                }

                versionFileStream.Write(Encoding.UTF8.GetBytes(Environment.NewLine));
            }

            return true;
        }

        public static IMarkdownBuilder BuildReleaseNotes(ReleasePreview preview)
        {
            var changes = preview.Changes;
            var breakChanges = changes.Major;
            var unknownChanges = changes.Unknown;

            var features = changes.Minor
                .Where(m => m.Type is "feat" or ":sparkles:")
                .ToList();

            var minorChanges = changes.Minor
                .Where(m => m.Type is not ("feat" or ":sparkles:"))
                .Concat(changes.Patch)
                .ToList();

            var markdownBuilder = new MarkdownBuilder();
            markdownBuilder.Header($"Release v.{preview.VersionDefinition}");
            markdownBuilder.Bullet($"Tagged as `{preview.Tag}`");
            markdownBuilder.Bullet($"At {DateTime.Today.ToShortDateString()} {DateTime.Now.ToLongTimeString()}");

            if (breakChanges.Count > 0)
            {
                markdownBuilder.WriteLine();
                markdownBuilder.Header("Breaking changes", 2);

                foreach (var change in breakChanges)
                {
                    markdownBuilder.Bullet($"{change.Type}: {change.Description}");
                    WriteLinks(markdownBuilder, change);
                }
            }

            if (features.Count > 0)
            {
                markdownBuilder.WriteLine();
                markdownBuilder.Header("New features", 2);

                foreach (var feature in features)
                {
                    markdownBuilder.Bullet(feature.Description);
                    WriteLinks(markdownBuilder, feature);
                }
            }

            if (minorChanges.Count > 0)
            {
                markdownBuilder.WriteLine();
                markdownBuilder.Header("Minor changes", 2);

                foreach (var change in minorChanges)
                {
                    markdownBuilder.Bullet($"{change.Type}: {change.Description}");
                    WriteLinks(markdownBuilder, change);
                }
            }

            if (unknownChanges.Count > 0)
            {
                markdownBuilder.WriteLine();
                markdownBuilder.Header("Unknown changes", 2);

                foreach (var unknown in unknownChanges)
                {
                    markdownBuilder.Bullet($"{unknown.Sha[..7]}: {unknown.MessageShort}");
                }
            }

            return markdownBuilder;
        }

        private static void WriteLinks(MarkdownBuilder markdownBuilder, IConventionalMessage change)
        {
            foreach (var urlLink in change.Links)
            {
                markdownBuilder.Bullet(1);
                markdownBuilder.Link(urlLink, urlLink);
                markdownBuilder.WriteLine();
            }
        }
    }
}

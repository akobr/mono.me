using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Abstractions;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;
using _42.Platform.Storyteller;
using _42.Platform.Storyteller.Transferring;
using Newtonsoft.Json.Linq;

namespace _42.Platform.Exhibition.Apps.Shared.UnitTests.Stage;

// The files of a data set's folder, read as a seed reads them (DbCreator's DataSetFolder and DataSetKeyValues): the
// documents by the platform's reader of an export's folder, so each kind is parsed as the platform parses it, and the
// pairs in the format of the key/value import. A file that the platform would refuse stops the load.
internal sealed class ExhibitStageFiles
{
    private const string ManifestFileName = "set.json";
    private const string KeyValuesFileName = "key-values.json";

    // The files at the root of a set that are not documents of the view.
    private static readonly string[] RootFiles = [ManifestFileName, KeyValuesFileName, "project-settings.json", "annotations.jsonl"];

    private static readonly JsonSerializerOptions KeyValueOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
        Converters = { new JsonStringEnumConverter(allowIntegerValues: false) },
    };

    private ExhibitStageFiles(string organization, string project, IReadOnlyList<ViewArchiveFile> documents, IReadOnlyList<KeyValueDocumentItem> keyValues)
    {
        Organization = organization;
        Project = project;
        Documents = documents;
        KeyValues = keyValues;
    }

    // The target of the set, from its manifest.
    public string Organization { get; }

    public string Project { get; }

    public IReadOnlyList<ViewArchiveFile> Documents { get; }

    public IReadOnlyList<KeyValueDocumentItem> KeyValues { get; }

    public static ExhibitStageFiles Read(IFileSystem fileSystem, string folder)
    {
        if (!fileSystem.Directory.Exists(folder))
        {
            throw new DirectoryNotFoundException($"The data set folder '{folder}' does not exist. A test project links the files of the set into its output.");
        }

        var manifest = JObject.Parse(fileSystem.File.ReadAllText(fileSystem.Path.Combine(folder, ManifestFileName)));
        var documents = ViewArchiveReader.Read(GetEntries(fileSystem, folder), new ViewTransferOptions());
        var failed = documents.Files.FirstOrDefault(file => file.ErrorCode is not null);

        if (failed is not null)
        {
            throw new InvalidDataException($"The file '{failed.Path}' of the data set cannot be read ({failed.ErrorCode}): {failed.Message}");
        }

        return new ExhibitStageFiles(
            Required(manifest, "Organization"),
            Required(manifest, "Project"),
            documents.Files,
            ReadKeyValues(fileSystem, folder));
    }

    private static List<ViewArchiveEntry> GetEntries(IFileSystem fileSystem, string folder)
    {
        var entries = new List<ViewArchiveEntry>();
        Collect(fileSystem, folder, string.Empty, entries);
        return entries;
    }

    // Every file below the folder but the hidden paths, with its path from the root of the set.
    private static void Collect(IFileSystem fileSystem, string directory, string prefix, List<ViewArchiveEntry> entries)
    {
        foreach (var file in fileSystem.Directory.EnumerateFiles(directory))
        {
            var path = prefix + fileSystem.Path.GetFileName(file);

            if (!ViewArchiveNames.IsSkippedPath(path) && !RootFiles.Contains(path, StringComparer.Ordinal))
            {
                entries.Add(new ViewArchiveEntry(path, fileSystem.FileInfo.New(file).Length, () => fileSystem.File.OpenRead(file)));
            }
        }

        foreach (var child in fileSystem.Directory.EnumerateDirectories(directory))
        {
            var path = prefix + fileSystem.Path.GetFileName(child);

            if (!ViewArchiveNames.IsSkippedPath(path))
            {
                Collect(fileSystem, child, path + "/", entries);
            }
        }
    }

    private static IReadOnlyList<KeyValueDocumentItem> ReadKeyValues(IFileSystem fileSystem, string folder)
    {
        var path = fileSystem.Path.Combine(folder, KeyValuesFileName);

        if (!fileSystem.File.Exists(path))
        {
            return [];
        }

        var document = JsonSerializer.Deserialize<KeyValueDocument>(fileSystem.File.ReadAllText(path), KeyValueOptions)
            ?? throw new InvalidDataException($"The key/value pairs '{path}' are not a document.");

        return string.Equals(document.Format, KeyValueDocument.CurrentFormat, StringComparison.Ordinal)
            ? document.Items
            : throw new InvalidDataException($"The key/value pairs '{path}' have the format '{document.Format}', not '{KeyValueDocument.CurrentFormat}'.");
    }

    private static string Required(JObject manifest, string member)
    {
        return manifest.Value<string>(member)
            ?? throw new InvalidDataException($"The manifest of the data set has no '{member}'.");
    }
}

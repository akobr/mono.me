using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using _42.Monorepo.Cli.Triggers.Snapshots;

namespace _42.Monorepo.Cli.Triggers.Dependencies;

/// <summary>
/// Reads the local packages (<c>file:</c> and <c>link:</c>) that a <c>package.json</c> depends on.
/// </summary>
public sealed class NpmDependencyProvider : IDependencyProvider
{
    private const string PACKAGE_FILE = "package.json";

    private static readonly string[] Sections = ["dependencies", "devDependencies", "optionalDependencies", "peerDependencies"];
    private static readonly string[] LocalPrefixes = ["file:", "link:"];

    public void AddDependencies(DependencySource source, DependencyGraph graph)
    {
        foreach (var packageFile in source.Snapshot.Files.Where(file => RepositoryPath.GetName(file) == PACKAGE_FILE))
        {
            graph.AddProject(packageFile);

            // A submodule can have this name too, and has no text.
            var package = source.Snapshot.Read(packageFile, Parse) ?? Parse(string.Empty);

            if (package.Error is not null)
            {
                graph.AddNote($"{packageFile} cannot be read, so its dependencies are unknown: {package.Error}");
                continue;
            }

            AddReferences(packageFile, package, source.Snapshot, graph);
        }
    }

    private static PackageFile Parse(string text)
    {
        try
        {
            using var document = JsonDocument.Parse(text);
            return new PackageFile(GetLocalVersions(document.RootElement).ToList(), null);
        }
        catch (Exception exception) when (exception is JsonException or InvalidOperationException)
        {
            // The second one is for half of a character, such as '\ud800', which is found only when its text is read.
            return new PackageFile([], exception.Message);
        }
    }

    private static IEnumerable<LocalVersion> GetLocalVersions(JsonElement package)
    {
        if (package.ValueKind is not JsonValueKind.Object)
        {
            yield break;
        }

        foreach (var section in Sections)
        {
            if (!package.TryGetProperty(section, out var dependencies) || dependencies.ValueKind is not JsonValueKind.Object)
            {
                continue;
            }

            foreach (var dependency in dependencies.EnumerateObject())
            {
                var version = dependency.Value.ValueKind is JsonValueKind.String ? dependency.Value.GetString()! : string.Empty;

                if (LocalPrefixes.FirstOrDefault(prefix => version.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) is { } prefix)
                {
                    yield return new LocalVersion(version, version[prefix.Length..]);
                }
            }
        }
    }

    private static void AddReferences(string packageFile, PackageFile package, ICommitSnapshot snapshot, DependencyGraph graph)
    {
        foreach (var (version, relativePath) in package.LocalVersions)
        {
            if (RepositoryPath.Combine(RepositoryPath.GetFolder(packageFile), relativePath) is not { } path)
            {
                graph.AddNote($"{packageFile} uses '{version}', which is not in the repository.");
                continue;
            }

            var usedPackage = path.Length > 0 ? $"{path}/{PACKAGE_FILE}" : PACKAGE_FILE;

            if (snapshot.FindIgnoringCase(usedPackage) is { } knownPackage)
            {
                graph.AddProjectReference(packageFile, knownPackage);
                continue;
            }

            // An archive, or a package that is gone.
            graph.AddInputPath(packageFile, path, snapshot);
            graph.AddInputPath(packageFile, usedPackage, snapshot);
        }
    }

    /// <summary>
    /// What a <c>package.json</c> says, wherever it is.
    /// </summary>
    private sealed record PackageFile(IReadOnlyList<LocalVersion> LocalVersions, string? Error);

    private sealed record LocalVersion(string Text, string Path);
}

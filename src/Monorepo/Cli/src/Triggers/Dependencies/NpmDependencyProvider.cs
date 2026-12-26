using System;
using System.Linq;
using System.Text.Json;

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

            try
            {
                using var document = JsonDocument.Parse(source.Snapshot.ReadText(packageFile) ?? string.Empty);
                AddReferences(packageFile, document.RootElement, source, graph);
            }
            catch (JsonException exception)
            {
                graph.AddNote($"{packageFile} cannot be read, so its dependencies are unknown: {exception.Message}");
            }
        }
    }

    private static void AddReferences(string packageFile, JsonElement package, DependencySource source, DependencyGraph graph)
    {
        if (package.ValueKind is not JsonValueKind.Object)
        {
            return;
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
                var prefix = LocalPrefixes.FirstOrDefault(prefix => version.StartsWith(prefix, StringComparison.OrdinalIgnoreCase));

                if (prefix is null)
                {
                    continue;
                }

                if (RepositoryPath.Combine(RepositoryPath.GetFolder(packageFile), version[prefix.Length..]) is not { } path)
                {
                    graph.AddNote($"{packageFile} uses '{version}', which is not in the repository.");
                    continue;
                }

                var usedPackage = path.Length > 0 ? $"{path}/{PACKAGE_FILE}" : PACKAGE_FILE;

                if (source.Snapshot.FindIgnoringCase(usedPackage) is { } knownPackage)
                {
                    graph.AddProjectReference(packageFile, knownPackage);
                    continue;
                }

                // An archive, or a package that is gone.
                graph.AddInputPath(packageFile, path, source.Snapshot);
                graph.AddInputPath(packageFile, usedPackage, source.Snapshot);
            }
        }
    }
}

using System;
using System.Linq;
using System.Xml;
using System.Xml.Linq;
using _42.Monorepo.Cli.Triggers.Snapshots;

namespace _42.Monorepo.Cli.Triggers.Dependencies;

/// <summary>
/// Reads the references of all project files, and the files that a project links or imports from outside of its own folder. The
/// XML is read as it is: this needs no SDK and no restore, but does not know what an MSBuild property contains.
/// </summary>
public sealed class MsBuildDependencyProvider : IDependencyProvider
{
    private const string PROJECT_REFERENCE = "ProjectReference";

    public void AddDependencies(DependencySource source, DependencyGraph graph)
    {
        foreach (var projectFile in source.Snapshot.Files.Where(RepositoryItems.IsProjectFile))
        {
            graph.AddProject(projectFile);
            XDocument document;

            try
            {
                document = XDocument.Parse(source.Snapshot.ReadText(projectFile) ?? string.Empty);
            }
            catch (XmlException exception)
            {
                graph.AddNote($"{projectFile} cannot be read, so its dependencies are unknown: {exception.Message}");
                continue;
            }

            AddProjectReferences(projectFile, document, source.Snapshot, graph);
            AddInputs(projectFile, document, source.Snapshot, graph);
        }
    }

    private static void AddProjectReferences(string projectFile, XDocument document, ICommitSnapshot snapshot, DependencyGraph graph)
    {
        foreach (var include in document
                     .Descendants()
                     .Where(element => element.Name.LocalName == PROJECT_REFERENCE)
                     .SelectMany(GetIncludes))
        {
            if (Resolve(projectFile, include) is not { } path)
            {
                graph.AddNote($"{projectFile} references '{include}', which cannot be followed; add it to the 'dependencies' of the item.");
                continue;
            }

            if (GlobPattern.HasWildcard(path))
            {
                var pattern = GlobPattern.Create(path);

                foreach (var match in snapshot.Files.Where(file => RepositoryItems.IsProjectFile(file) && pattern.IsMatch(file)))
                {
                    graph.AddProjectReference(projectFile, match);
                }

                continue;
            }

            if (snapshot.HasFile(path))
            {
                graph.AddProjectReference(projectFile, path);
                continue;
            }

            // The project is gone, so the build of this one is broken: the deleted file has to affect it.
            graph.AddInput(projectFile, path);
        }
    }

    private static void AddInputs(string projectFile, XDocument document, ICommitSnapshot snapshot, DependencyGraph graph)
    {
        var projectFolder = RepositoryPath.GetFolder(projectFile);

        var includes = document
            .Descendants()
            .Where(element => element.Parent?.Name.LocalName == "ItemGroup" && element.Name.LocalName != PROJECT_REFERENCE)
            .SelectMany(GetIncludes);

        var imports = document
            .Descendants()
            .Where(element => element.Name.LocalName == "Import")
            .Select(element => element.Attribute("Project")?.Value)
            .OfType<string>();

        foreach (var include in includes.Concat(imports))
        {
            // Only paths that go up can leave the folder; the names of packages, namespaces and so on do not.
            if (!include.Contains("..", StringComparison.Ordinal)
                || Resolve(projectFile, include) is not { } path
                || RepositoryPath.IsAtOrBelow(path, projectFolder))
            {
                continue;
            }

            if (GlobPattern.HasWildcard(path))
            {
                graph.AddInput(projectFile, GlobPattern.Create(path));
                continue;
            }

            graph.AddInput(projectFile, path);

            // Such as <Content Include="..\data\" />.
            if (snapshot.HasFolder(path))
            {
                graph.AddInput(projectFile, GlobPattern.Create(path + "/**"));
            }
        }
    }

    private static string[] GetIncludes(XElement element)
    {
        return element.Attribute("Include")?.Value.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries) ?? [];
    }

    private static string? Resolve(string projectFile, string include)
    {
        include = include
            .Replace("$(MSBuildThisFileDirectory)", string.Empty, StringComparison.OrdinalIgnoreCase)
            .Replace("$(MSBuildProjectDirectory)", ".", StringComparison.OrdinalIgnoreCase);

        return include.Contains("$(", StringComparison.Ordinal)
            ? null
            : RepositoryPath.Combine(RepositoryPath.GetFolder(projectFile), Uri.UnescapeDataString(include));
    }
}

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
    private const string PROPERTY = "$(";

    // The places of the SDK, the packages and the output. What is there is no source of the repository.
    private static readonly string[] ForeignFolders =
    [
        "$(MSBuild",
        "$(NuGet",
        "$(Pkg",
        "$(OutputPath)",
        "$(OutDir)",
        "$(TargetDir)",
        "$(PublishDir)",
        "$(BaseOutputPath)",
        "$(IntermediateOutputPath)",
        "$(BaseIntermediateOutputPath)",
    ];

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
                AddNote(projectFile, include, graph);
                continue;
            }

            if (GlobPattern.HasWildcard(path))
            {
                var pattern = GlobPattern.CreateForMsBuild(path);

                foreach (var match in snapshot.Files.Where(file => RepositoryItems.IsProjectFile(file) && pattern.IsMatch(file)))
                {
                    graph.AddProjectReference(projectFile, match);
                }

                graph.AddInputPattern(projectFile, path, snapshot);
                continue;
            }

            if (snapshot.FindIgnoringCase(path) is { } usedProjectFile && RepositoryItems.IsProjectFile(usedProjectFile))
            {
                graph.AddProjectReference(projectFile, usedProjectFile);
                continue;
            }

            // A build script such as 'generate.proj', which is no project here. Or the project is gone, so the build of this one
            // is broken: the deleted file has to affect it.
            graph.AddInputPath(projectFile, path, snapshot);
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
            if (IsUnknownPath(include))
            {
                AddNote(projectFile, include, graph);
                continue;
            }

            // Only paths that go up can leave the folder; the names of packages, namespaces and so on do not.
            if (!include.Contains("..", StringComparison.Ordinal)
                || Resolve(projectFile, include) is not { } path
                || RepositoryPath.IsAtOrBelow(path, projectFolder))
            {
                continue;
            }

            if (GlobPattern.HasWildcard(path))
            {
                graph.AddInputPattern(projectFile, path, snapshot);
                continue;
            }

            graph.AddInputPath(projectFile, path, snapshot);
        }
    }

    private static void AddNote(string projectFile, string include, DependencyGraph graph)
    {
        graph.AddNote($"{projectFile} uses '{include}', which cannot be followed; add it to the 'dependencies' of the item.");
    }

    /// <summary>
    /// Determines whether a text is a path with a property whose value is not known here.
    /// </summary>
    private static bool IsUnknownPath(string include)
    {
        include = ReplaceKnownProperties(include);

        return include.Contains(PROPERTY, StringComparison.Ordinal)
            && include.AsSpan().IndexOfAny('/', '\\') >= 0
            && !ForeignFolders.Any(folder => include.StartsWith(folder, StringComparison.OrdinalIgnoreCase));
    }

    private static string[] GetIncludes(XElement element)
    {
        return element.Attribute("Include")?.Value.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries) ?? [];
    }

    private static string? Resolve(string projectFile, string include)
    {
        include = ReplaceKnownProperties(include);

        return include.Contains(PROPERTY, StringComparison.Ordinal)
            ? null
            : RepositoryPath.Combine(RepositoryPath.GetFolder(projectFile), Uri.UnescapeDataString(include));
    }

    // The folder of the project file. The first two end with a slash.
    private static string ReplaceKnownProperties(string include)
    {
        return include
            .Replace("$(MSBuildThisFileDirectory)", string.Empty, StringComparison.OrdinalIgnoreCase)
            .Replace("$(ProjectDir)", string.Empty, StringComparison.OrdinalIgnoreCase)
            .Replace("$(MSBuildProjectDirectory)", ".", StringComparison.OrdinalIgnoreCase);
    }
}

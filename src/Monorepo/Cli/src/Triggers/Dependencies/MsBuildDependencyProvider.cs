using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;
using _42.Monorepo.Cli.Triggers.Snapshots;

namespace _42.Monorepo.Cli.Triggers.Dependencies;

/// <summary>
/// Reads the references of all project files, and the files that a project links or imports from outside of its own folder. The
/// XML is read as it is: this needs no SDK and no restore, but does not know what a property or a list of items contains.
/// </summary>
public sealed partial class MsBuildDependencyProvider : IDependencyProvider
{
    private const string PROJECT_REFERENCE = "ProjectReference";
    private const string PROPERTY = "$(";
    private const string ITEMS = "@(";

    // The places of the SDK, the tools, the packages and the output. What is there is no source of the repository.
    private static readonly string[] ForeignPaths =
    [
        "$(MSBuildBinPath)",
        "$(MSBuildExtensionsPath",
        "$(MSBuildFrameworkToolsPath",
        "$(MSBuildProgramFiles32)",
        "$(MSBuildProjectExtensionsPath)",
        "$(MSBuildSDKExtras",
        "$(MSBuildSDKsPath)",
        "$(MSBuildToolsPath",
        "$(MSBuildUserExtensionsPath)",
        "$(NuGet",
        "$(Pkg",
        "$(OutputPath)",
        "$(OutDir)",
        "$(TargetDir)",
        "$(TargetPath)",
        "$(TargetRefPath)",
        "$(DocumentationFile)",
        "$(ProjectDepsFilePath)",
        "$(ProjectRuntimeConfigFilePath)",
        "$(PublishDir)",
        "$(BaseOutputPath)",
        "$(IntermediateOutputPath)",
        "$(BaseIntermediateOutputPath)",
        "$(VSToolsPath)",
        "$(VCTargetsPath)",
        "$(UserRootDir)",
        "$(DacPacRootPath)",
        "$(FSharpTargetsPath)",
        "$(SQLDBExtensionsRefPath)",
        "$(WixTargetsPath)",
    ];

    // What starts with the name of the project, or is a file at the root of its package, is a file in its own folder.
    private static readonly string[] OwnPaths =
    [
        "$(AssemblyName)",
        "$(MSBuildProjectFile)",
        "$(MSBuildProjectFullPath)",
        "$(MSBuildProjectName)",
        "$(MSBuildThisFile)",
        "$(MSBuildThisFileFullPath)",
        "$(MSBuildThisFileName)",
        "$(PackageIcon)",
        "$(PackageId)",
        "$(PackageLicenseFile)",
        "$(PackageReadmeFile)",
        "$(ProjectName)",
        "$(RootNamespace)",
        "$(TargetName)",
    ];

    // Their values are always paths; the ones of other items can be names.
    private static readonly string[] FileItems = ["AdditionalFiles", "Compile", "Content", "EmbeddedResource", "None"];

    [GeneratedRegex("%([0-9A-F]{2})", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase)]
    private static partial Regex EscapeRegex { get; }

    public void AddDependencies(DependencySource source, DependencyGraph graph)
    {
        foreach (var projectFile in source.Snapshot.Files.Where(RepositoryItems.IsProjectFile))
        {
            graph.AddProject(projectFile);

            // A submodule can have the name of a project file, and has no text.
            var project = source.Snapshot.Read(projectFile, Parse) ?? Parse(string.Empty);

            if (project.Error is not null)
            {
                graph.AddNote($"{projectFile} cannot be read, so its dependencies are unknown: {project.Error}");
                continue;
            }

            AddProjectReferences(projectFile, project, source.Snapshot, graph);
            AddInputs(projectFile, project, source.Snapshot, graph);
        }
    }

    private static ProjectFile Parse(string text)
    {
        XDocument document;

        try
        {
            document = XDocument.Parse(text);
        }
        catch (XmlException exception)
        {
            return new ProjectFile([], [], exception.Message);
        }

        var references = document
            .Descendants()
            .Where(element => element.Name.LocalName == PROJECT_REFERENCE)
            .SelectMany(element => GetPaths(element, "Include"));

        var includes = document
            .Descendants()
            .Where(element => element.Parent?.Name.LocalName == "ItemGroup" && element.Name.LocalName != PROJECT_REFERENCE)
            .SelectMany(element => GetPaths(element, "Include").Select(include => new ProjectInput(include, FileItems.Contains(element.Name.LocalName))));

        var imports = document
            .Descendants()
            .Where(element => element.Name.LocalName == "Import")
            .SelectMany(element => GetPaths(element, "Project"))
            .Select(include => new ProjectInput(include, true));

        return new ProjectFile(references.ToList(), includes.Concat(imports).ToList(), null);
    }

    private static void AddProjectReferences(string projectFile, ProjectFile project, ICommitSnapshot snapshot, DependencyGraph graph)
    {
        foreach (var include in project.References)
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

    private static void AddInputs(string projectFile, ProjectFile project, ICommitSnapshot snapshot, DependencyGraph graph)
    {
        var projectFolder = RepositoryPath.GetFolder(projectFile);

        foreach (var (include, isPath) in project.Inputs)
        {
            if (IsUnknownPath(include, isPath))
            {
                AddNote(projectFile, include, graph);
                continue;
            }

            // The names of packages, namespaces and so on are no paths, but they look like files in the folder of the project.
            if (Resolve(projectFile, include) is not { } path || RepositoryPath.IsAtOrBelow(path, projectFolder))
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
    /// Determines whether a text is a path out of the folder of the project that a property hides.
    /// </summary>
    /// <param name="include">The text.</param>
    /// <param name="isPath">Whether the text is a path in any case; otherwise it is one when it has a slash.</param>
    private static bool IsUnknownPath(string include, bool isPath)
    {
        include = ReplaceKnownProperties(include);

        while (include is ['.', '/' or '\\', ..])
        {
            include = include[2..].TrimStart('/', '\\');
        }

        if (!include.Contains(PROPERTY, StringComparison.Ordinal) || StartsWithAny(ForeignPaths))
        {
            return false;
        }

        if (include.Contains("..", StringComparison.Ordinal))
        {
            return true;
        }

        // Such as 'runtimes/$(RuntimeIdentifier)/x.dll', which stays in the folder of the project.
        if (!include.StartsWith(PROPERTY, StringComparison.Ordinal) || StartsWithAny(OwnPaths))
        {
            return false;
        }

        // Without a slash too: the property of a folder often ends with one, as in '$(SolutionDir)Shared.cs'.
        return isPath || include.AsSpan().IndexOfAny('/', '\\') >= 0;

        bool StartsWithAny(string[] properties)
        {
            return properties.Any(property => include.StartsWith(property, StringComparison.OrdinalIgnoreCase));
        }
    }

    // An import can be a list too.
    private static string[] GetPaths(XElement element, string attribute)
    {
        return element.Attribute(attribute)?.Value.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries) ?? [];
    }

    private static string? Resolve(string projectFile, string include)
    {
        include = ReplaceKnownProperties(include);

        return include.Contains(PROPERTY, StringComparison.Ordinal) || include.Contains(ITEMS, StringComparison.Ordinal)
            ? null
            : RepositoryPath.Combine(RepositoryPath.GetFolder(projectFile), Unescape(include));
    }

    // As MSBuild does it: every escape is one character, so 'caf%E9' is 'café'. In a URI it would be a byte of UTF-8.
    private static string Unescape(string include)
    {
        return EscapeRegex.Replace(include, match => ((char)byte.Parse(match.Groups[1].ValueSpan, NumberStyles.HexNumber, CultureInfo.InvariantCulture)).ToString());
    }

    // The folder of the project file. The first two end with a slash, but many projects write another one after them.
    private static string ReplaceKnownProperties(string include)
    {
        return include
            .Replace("$(MSBuildThisFileDirectory)", "./", StringComparison.OrdinalIgnoreCase)
            .Replace("$(ProjectDir)", "./", StringComparison.OrdinalIgnoreCase)
            .Replace("$(MSBuildProjectDirectory)", ".", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// What a project file says, wherever it is.
    /// </summary>
    private sealed record ProjectFile(IReadOnlyList<string> References, IReadOnlyList<ProjectInput> Inputs, string? Error);

    private sealed record ProjectInput(string Include, bool IsPath);
}

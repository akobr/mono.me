using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using _42.CLI.Toolkit.Output;
using _42.Platform.Cli.Commands.Configuration;
using _42.Platform.Cli.Commands.KeyValues;
using _42.Platform.Cli.Commands.Schemas;
using _42.Platform.Cli.Commands.Templates;
using _42.Platform.Cli.Commands.Views;
using _42.Platform.Cli.Output;
using _42.Platform.Cli.Services.Projects;
using _42.Platform.Storyteller;
using _42.Platform.Storyteller.Sdk;
using McMaster.Extensions.CommandLineUtils;
using SdkAnnotation = _42.Platform.Storyteller.Sdk.Annotation;

namespace _42.Platform.Cli.Commands.Storyteller;

[Subcommand(
    typeof(StorytellerGetCommand),
    typeof(StorytellerSetCommand),
    typeof(StorytellerEditCommand),
    typeof(StorytellerDeleteCommand),
    typeof(StorytellerRestoreCommand),
    typeof(StorytellerDeletedCommand),
    typeof(StorytellerHistoryCommand),
    typeof(StorytellerExportCommand),
    typeof(StorytellerImportCommand),
    typeof(ConfigGetCommand),
    typeof(KeyValueListCommand),
    typeof(TemplateGetCommand),
    typeof(SchemaCommand),
    typeof(ViewCommand))]

[Command(CommandNames.STORYTELLER, CommandNames.STORY, CommandNames.ANNOTATIONS, Description = "Retrieve the story of your platform (manage annotations).")]
public class StorytellerListCommand : BaseContextCommand
{
    private readonly IAnnotationsApiClient _annotationsApi;
    private readonly IProjectSettingsProvider _projectSettings;

    public StorytellerListCommand(
        IExtendedConsole console,
        IAnnotationsApiClient annotationsApi,
        ICommandContext context,
        IProjectSettingsProvider? projectSettings = null)
        : base(console, context)
    {
        _annotationsApi = annotationsApi;
        _projectSettings = projectSettings ?? BuiltInProjectSettings.Instance;
    }

    [Option("-r|--responsibilities", CommandOptionType.SingleValue, Description = "Query responsibilities by name.")]
    public string? QueryResponsibilities { get; set; }

    [Option("-s|--subjects", CommandOptionType.SingleValue, Description = "Query subjects by name.")]
    public string? QuerySubjects { get; set; }

    [Option("-u|--usages", CommandOptionType.NoValue, Description = "Query usages, can be combined with responsibilities or subjects.")]
    public bool QueryUsages { get; set; }

    [Option("-c|--contexts", CommandOptionType.SingleValue, Description = "Query contexts by name.")]
    public string? QueryContexts { get; set; }

    [Option("-e|--executions", CommandOptionType.NoValue, Description = "Query executions, can be combined with responsibilities, subjects, or contexts.")]
    public bool QueryExecutions { get; set; }

    [Option("-d|--descendants", CommandOptionType.SingleValue, Description = "Retrieve descendants of a specific annotation.")]
    public string? QueryDescendants { get; set; }

    [Option("-t|--tree", CommandOptionType.NoValue, Description = "Show the results as a tree, of subjects unless --tree-root names another root.")]
    public bool ShowAsTree { get; set; }

    [Option("-b|--tree-root", CommandOptionType.SingleValue, Description = "The root of the tree: subject (sbt, the default) or responsibility (rst). Implies --tree.")]
    public string? TreeBaseAnnotationType { get; set; }

    [Option("-k|--continuation-token", CommandOptionType.SingleValue, Description = "The continuation token for next results page.")]
    public string? ContinuationToken { get; set; }

    [Option("-i|--inactive", CommandOptionType.NoValue, Description = "Include disabled, scheduled and expired annotations.")]
    public bool IncludeInactive { get; set; }

    [Option("--deleted", CommandOptionType.NoValue, Description = "Include deleted annotations.")]
    public bool IncludeDeleted { get; set; }

    [Option("-a|--all", CommandOptionType.NoValue, Description = "Include every annotation: disabled, scheduled, expired and deleted ones.")]
    public bool IncludeAll { get; set; }

    // null keeps the API default: only active annotations
    private bool? InactiveFlag => IncludeInactive || IncludeAll ? true : null;

    private bool? DeletedFlag => IncludeDeleted || IncludeAll ? true : null;

    private DateTimeOffset Now { get; set; }

    // The tree --tree-root asks for, in any case and without the surrounding white space: subject or sbt, responsibility
    // or rst. Without the option it is the tree of subjects; any other value, an empty one included, is refused.
    internal static bool TryParseTreeRoot(string? value, out StoryTreeRoot root)
    {
        switch (value?.Trim().ToLowerInvariant())
        {
            case null:
            case "subject":
            case AnnotationTypeCodes.Subject:
                root = StoryTreeRoot.Subject;
                return true;
            case "responsibility":
            case AnnotationTypeCodes.Responsibility:
                root = StoryTreeRoot.Responsibility;
                return true;
            default:
                root = default;
                return false;
        }
    }

    protected override async Task<int> ExecuteAsync()
    {
        Now = DateTimeOffset.UtcNow;

        // checked before any call, whether or not --tree is given
        if (!TryParseTreeRoot(TreeBaseAnnotationType, out var treeRoot))
        {
            Console.WriteErrorLine($"Unknown tree root '{TreeBaseAnnotationType}'; use subject (sbt) or responsibility (rst).");
            return ExitCodes.ERROR_WRONG_INPUT;
        }

        // --tree-root names the root of a tree, so it asks for the tree too
        if (ShowAsTree || TreeBaseAnnotationType is not null)
        {
            await RenderTreeAsync(treeRoot);
            return ExitCodes.SUCCESS;
        }

        if (!string.IsNullOrWhiteSpace(QueryDescendants)
            && AnnotationKey.TryParse(QueryDescendants, out var annotationKey))
        {
            await RenderDescendantsAsync(annotationKey);
            return ExitCodes.SUCCESS;
        }

        var hasCustomQuery = false;

        if (!string.IsNullOrWhiteSpace(QuerySubjects))
        {
            hasCustomQuery = true;
            await RenderSubjectsAsync();
        }

        if (!string.IsNullOrWhiteSpace(QueryResponsibilities))
        {
            hasCustomQuery = true;
            await RenderResponsibilitiesAsync();
        }

        if (QueryUsages)
        {
            hasCustomQuery = true;
            await RenderUsagesAsync();
        }

        if (!string.IsNullOrWhiteSpace(QueryContexts))
        {
            hasCustomQuery = true;
            await RenderContextsAsync();
        }

        if (QueryExecutions)
        {
            hasCustomQuery = true;
            await RenderExecutionsAsync();
        }

        if (!hasCustomQuery)
        {
            await RenderAnnotationsAsync();
        }

        return ExitCodes.SUCCESS;
    }

    // The key, and the status of an annotation that is not active.
    private void WriteAnnotation(SdkAnnotation annotation)
    {
        var marker = AnnotationConsoleExtensions.FormatStatusMarker(annotation, Now);

        if (marker.Length < 1)
        {
            Console.WriteLine($"- {annotation.AnnotationKey}");
            return;
        }

        Console.WriteLine($"- {annotation.AnnotationKey} ", marker.ThemedLowlight(Console.Theme));
    }

    private string StatusSuffix(SdkAnnotation annotation)
    {
        var marker = AnnotationConsoleExtensions.FormatStatusMarker(annotation, Now);
        return marker.Length < 1 ? string.Empty : $" {marker}";
    }

    private async Task RenderSubjectsAsync()
    {
        var response = await _annotationsApi.GetSubjectsAsync(
            Context.OrganizationName,
            Context.ProjectName,
            Context.ViewName,
            nameQuery: QuerySubjects,
            continuationToken: ContinuationToken,
            includeInactive: InactiveFlag,
            includeDeleted: DeletedFlag);

        var display = await _projectSettings.GetDisplayAsync();
        Console.WriteHeader(display.PluralOf(AnnotationTypeCodes.Subject));

        if (response.Annotations.Count < 1)
        {
            Console.WriteLine("No subject exists yet.".ThemedLowlight(Console.Theme));
        }

        foreach (var annotation in response.Annotations)
        {
            WriteAnnotation(annotation);
        }

        if (!string.IsNullOrWhiteSpace(response.ContinuationToken))
        {
            Console.WriteLine();
            Console.WriteLine("More subjects available, use continuation token to retrieve next page:".ThemedLowlight(Console.Theme));
            Console.WriteLine($"  {response.ContinuationToken}");
        }

        Console.WriteLine();
    }

    private async Task RenderResponsibilitiesAsync()
    {
        var response = await _annotationsApi.GetResponsibilitiesAsync(
            Context.OrganizationName,
            Context.ProjectName,
            Context.ViewName,
            nameQuery: QueryResponsibilities,
            continuationToken: ContinuationToken,
            includeInactive: InactiveFlag,
            includeDeleted: DeletedFlag);

        var display = await _projectSettings.GetDisplayAsync();
        Console.WriteHeader(display.PluralOf(AnnotationTypeCodes.Responsibility));

        if (response.Annotations.Count < 1)
        {
            Console.WriteLine("No responsibility exists yet.".ThemedLowlight(Console.Theme));
        }

        foreach (var annotation in response.Annotations)
        {
            WriteAnnotation(annotation);
        }

        if (!string.IsNullOrWhiteSpace(response.ContinuationToken))
        {
            Console.WriteLine();
            Console.WriteLine("More responsibilities available, use continuation token to retrieve next page:".ThemedLowlight(Console.Theme));
            Console.WriteLine($"  {response.ContinuationToken}");
        }

        Console.WriteLine();
    }

    private async Task RenderUsagesAsync()
    {
        var response = await _annotationsApi.GetUsagesAsync(
            Context.OrganizationName,
            Context.ProjectName,
            Context.ViewName,
            responsibilityNameQuery: QueryResponsibilities,
            subjectNameQuery: QuerySubjects,
            continuationToken: ContinuationToken,
            includeInactive: InactiveFlag,
            includeDeleted: DeletedFlag);

        var display = await _projectSettings.GetDisplayAsync();
        Console.WriteHeader(display.PluralOf(AnnotationTypeCodes.Usage));

        if (response.Annotations.Count < 1)
        {
            Console.WriteLine("No usage exists yet.".ThemedLowlight(Console.Theme));
        }

        foreach (var annotation in response.Annotations)
        {
            WriteAnnotation(annotation);
        }

        if (!string.IsNullOrWhiteSpace(response.ContinuationToken))
        {
            Console.WriteLine();
            Console.WriteLine("More usages available, use continuation token to retrieve next page:".ThemedLowlight(Console.Theme));
            Console.WriteLine($"  {response.ContinuationToken}");
        }

        Console.WriteLine();
    }

    private async Task RenderContextsAsync()
    {
        var response = await _annotationsApi.GetContextsAsync(
            Context.OrganizationName,
            Context.ProjectName,
            Context.ViewName,
            subjectNameQuery: QuerySubjects,
            nameQuery: QueryContexts,
            continuationToken: ContinuationToken,
            includeInactive: InactiveFlag,
            includeDeleted: DeletedFlag);

        var display = await _projectSettings.GetDisplayAsync();
        Console.WriteHeader(display.PluralOf(AnnotationTypeCodes.Context));

        if (response.Annotations.Count < 1)
        {
            Console.WriteLine("No context exists yet.".ThemedLowlight(Console.Theme));
        }

        foreach (var annotation in response.Annotations)
        {
            WriteAnnotation(annotation);
        }

        if (!string.IsNullOrWhiteSpace(response.ContinuationToken))
        {
            Console.WriteLine();
            Console.WriteLine("More contexts available, use continuation token to retrieve next page:".ThemedLowlight(Console.Theme));
            Console.WriteLine($"  {response.ContinuationToken}");
        }

        Console.WriteLine();
    }

    private async Task RenderExecutionsAsync()
    {
        var response = await _annotationsApi.GetExecutionsAsync(
            Context.OrganizationName,
            Context.ProjectName,
            Context.ViewName,
            subjectNameQuery: QuerySubjects,
            responsibilityNameQuery: QueryResponsibilities,
            contextNameQuery: QueryContexts,
            continuationToken: ContinuationToken,
            includeInactive: InactiveFlag,
            includeDeleted: DeletedFlag);

        var display = await _projectSettings.GetDisplayAsync();
        Console.WriteHeader(display.PluralOf(AnnotationTypeCodes.Execution));

        if (response.Annotations.Count < 1)
        {
            Console.WriteLine("No execution exists yet.".ThemedLowlight(Console.Theme));
        }

        foreach (var annotation in response.Annotations)
        {
            WriteAnnotation(annotation);
        }

        if (!string.IsNullOrWhiteSpace(response.ContinuationToken))
        {
            Console.WriteLine();
            Console.WriteLine("More executions available, use continuation token to retrieve next page:".ThemedLowlight(Console.Theme));
            Console.WriteLine($"  {response.ContinuationToken}");
        }

        Console.WriteLine();
    }

    private async Task RenderDescendantsAsync(AnnotationKey annotationKey)
    {
        var response = await _annotationsApi.GetDescendantsAsync(
            Context.OrganizationName,
            Context.ProjectName,
            Context.ViewName,
            annotationKey,
            "all",
            ContinuationToken,
            InactiveFlag,
            DeletedFlag);

        Console.WriteHeader("All descendants");

        if (response.Annotations.Count < 1)
        {
            Console.WriteLine("No descendant exists yet.".ThemedLowlight(Console.Theme));
        }

        foreach (var annotation in response.Annotations)
        {
            WriteAnnotation(annotation);
        }

        if (!string.IsNullOrWhiteSpace(response.ContinuationToken))
        {
            Console.WriteLine();
            Console.WriteLine("More descendants available, use continuation token to retrieve next page:".ThemedLowlight(Console.Theme));
            Console.WriteLine($"  {response.ContinuationToken}");
        }
    }

    private async Task RenderAnnotationsAsync()
    {
        var response = await _annotationsApi.GetAnnotationsAsync(Context.OrganizationName, Context.ProjectName, Context.ViewName, ContinuationToken, InactiveFlag, DeletedFlag);
        Console.WriteHeader("Annotations");

        if (response.Annotations.Count < 1)
        {
            Console.WriteLine("No annotation exists yet.".ThemedLowlight(Console.Theme));
        }

        foreach (var annotation in response.Annotations)
        {
            WriteAnnotation(annotation);
        }

        if (!string.IsNullOrWhiteSpace(response.ContinuationToken))
        {
            Console.WriteLine();
            Console.WriteLine("More annotations available, use continuation token to retrieve next page:".ThemedLowlight(Console.Theme));
            Console.WriteLine($"  {response.ContinuationToken}");
        }
    }

    private Task RenderTreeAsync(StoryTreeRoot root)
    {
        return root == StoryTreeRoot.Responsibility
            ? RenderResponsibilityTreeAsync()
            : RenderSubjectTreeAsync();
    }

    private async Task RenderResponsibilityTreeAsync()
    {
        var response = await _annotationsApi.GetResponsibilitiesAsync(
            Context.OrganizationName,
            Context.ProjectName,
            Context.ViewName,
            nameQuery: QueryResponsibilities,
            continuationToken: ContinuationToken,
            includeInactive: InactiveFlag,
            includeDeleted: DeletedFlag);

        var display = await _projectSettings.GetDisplayAsync();
        var root = new Composition("Tree of responsibilities");

        if (response.Annotations.Count < 1)
        {
            root.Children.Add(new Composition(new ConsoleOutputThemedText(
                "No responsibility exists yet.",
                t => t.LowlightColor)));
        }

        foreach (var responsibility in response.Annotations)
        {
            var mapOfSubjects = new Dictionary<string, Composition>();

            var responsibilityNode = new Composition(new ConsoleOutputComposition(
                new ConsoleOutput(responsibility.Name),
                display.TreeTag(AnnotationTypeCodes.Responsibility, "responsibility", StatusSuffix(responsibility))));
            root.Children.Add(responsibilityNode);

            var executionsResponse = await _annotationsApi.GetExecutionsAsync(
                Context.OrganizationName,
                Context.ProjectName,
                Context.ViewName,
                subjectNameQuery: QuerySubjects,
                responsibilityNameQuery: responsibility.Name,
                contextNameQuery: QueryContexts,
                continuationToken: null,
                includeInactive: InactiveFlag,
                includeDeleted: DeletedFlag);

            foreach (var execution in executionsResponse.Annotations)
            {
                var key = AnnotationKey.Parse(execution.AnnotationKey);
                var subjectName = key.SubjectName;

                if (!mapOfSubjects.TryGetValue(subjectName, out var subjectNode))
                {
                    subjectNode = new Composition(new ConsoleOutputComposition(
                        new ConsoleOutput(subjectName),
                        display.TreeTag(AnnotationTypeCodes.Subject, "subject", string.Empty)));
                    mapOfSubjects.Add(subjectName, subjectNode);
                    responsibilityNode.Children.Add(subjectNode);
                }

                subjectNode.Children.Add(new Composition(new ConsoleOutputComposition(
                    new ConsoleOutput(key.ContextName),
                    display.TreeTag(AnnotationTypeCodes.Context, "context", StatusSuffix(execution)))));
            }

            foreach (var childNode in responsibilityNode.Children
                         .Where(node => node.Children.Count == 1))
            {
                childNode.Children.Clear();
            }
        }

        Console.WriteTree(root, node => node);

        if (!string.IsNullOrWhiteSpace(response.ContinuationToken))
        {
            Console.WriteLine();
            Console.WriteLine("More responsibilities available, use continuation token to retrieve next page:".ThemedLowlight(Console.Theme));
            Console.WriteLine($"  {response.ContinuationToken}");
        }
    }

    private async Task RenderSubjectTreeAsync()
    {
        var response = await _annotationsApi.GetSubjectsAsync(
            Context.OrganizationName,
            Context.ProjectName,
            Context.ViewName,
            nameQuery: QuerySubjects,
            continuationToken: ContinuationToken,
            includeInactive: InactiveFlag,
            includeDeleted: DeletedFlag);

        var display = await _projectSettings.GetDisplayAsync();
        var root = new Composition("Tree of subjects");

        if (response.Annotations.Count < 1)
        {
            root.Children.Add(new Composition(new ConsoleOutputThemedText(
                "No subject exists yet.",
                t => t.LowlightColor)));
        }

        foreach (var subject in response.Annotations)
        {
            var mapOfContexts = new Dictionary<string, Composition>();
            var subjectNode = new Composition(new ConsoleOutputComposition(
                new ConsoleOutput(subject.Name),
                display.TreeTag(AnnotationTypeCodes.Subject, "subject", StatusSuffix(subject))));
            root.Children.Add(subjectNode);

            var executionsResponse = await _annotationsApi.GetExecutionsAsync(
                Context.OrganizationName,
                Context.ProjectName,
                Context.ViewName,
                subjectNameQuery: subject.Name,
                responsibilityNameQuery: QueryResponsibilities,
                contextNameQuery: QueryContexts,
                continuationToken: null,
                includeInactive: InactiveFlag,
                includeDeleted: DeletedFlag);

            foreach (var execution in executionsResponse.Annotations)
            {
                var key = AnnotationKey.Parse(execution.AnnotationKey);
                var contextName = key.ContextName;

                if (!mapOfContexts.TryGetValue(contextName, out var contextNode))
                {
                    contextNode = new Composition(new ConsoleOutputComposition(
                        new ConsoleOutput(contextName),
                        display.TreeTag(AnnotationTypeCodes.Context, "context", string.Empty)));
                    mapOfContexts.Add(contextName, contextNode);
                    subjectNode.Children.Add(contextNode);
                }

                contextNode.Children.Add(new Composition(new ConsoleOutputComposition(
                    new ConsoleOutput(key.ResponsibilityName),
                    display.TreeTag(AnnotationTypeCodes.Responsibility, "responsibility", StatusSuffix(execution)))));
            }
        }

        Console.WriteTree(root, node => node);

        if (!string.IsNullOrWhiteSpace(response.ContinuationToken))
        {
            Console.WriteLine();
            Console.WriteLine("More subjects available, use continuation token to retrieve next page:".ThemedLowlight(Console.Theme));
            Console.WriteLine($"  {response.ContinuationToken}");
        }
    }
}

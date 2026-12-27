using System.IO.Abstractions;
using System.Threading.Tasks;
using _42.CLI.Toolkit.Output;
using _42.Platform.Cli.Configuration;
using _42.Platform.Cli.Output;
using _42.Platform.Cli.Services;
using _42.Platform.Storyteller.Sdk;
using McMaster.Extensions.CommandLineUtils;
using Microsoft.Extensions.Options;

namespace _42.Platform.Cli.Commands.Schemas;

[Command(CommandNames.EDIT, Description = "Edit the configuration schema of a descendant type under an ancestor. The schema has to exist already.")]
public class SchemaDescendantEditCommand : SchemaApiCommand
{
    private readonly IEditorService _editorService;
    private readonly EditorOptions _editorOptions;
    private readonly IFileSystem _fileSystem;

    public SchemaDescendantEditCommand(
        IExtendedConsole console,
        ICommandContext context,
        ISchemasApiClient schemasApi,
        IEditorService editorService,
        IOptions<EditorOptions> editorOptions,
        IFileSystem fileSystem)
        : base(console, context, schemasApi)
    {
        _editorService = editorService;
        _editorOptions = editorOptions.Value;
        _fileSystem = fileSystem;
    }

    [Argument(0, Description = "The ancestor annotation key.")]
    public string AnnotationKey { get; set; } = string.Empty;

    [Argument(1, Description = "The descendant annotation type code. It has to descend from the ancestor key: unt, usg, exe or uxe below rst; cnt, usg, exe or uxe below sbt; exe or uxe below usg or cnt; uxe below unt or exe. The API rejects any other type (InvalidKey).")]
    public string AnnotationType { get; set; } = string.Empty;

    [Option("-f|--force", CommandOptionType.NoValue, Description = "Store the schema even when existing configurations in the view do not comply.")]
    public bool Force { get; set; }

    [Option("-y|--yes", CommandOptionType.NoValue, Description = "Save the edited schema without asking for confirmation.")]
    public bool Yes { get; set; }

    protected override Task<int> ExecuteAsync()
    {
        var annotationKey = Console.ValidateAnnotationKey(AnnotationKey);
        var annotationType = Console.ValidateAnnotationType(AnnotationType);
        return SchemaOperations.EditAsync(
            Console,
            SchemasApi,
            Context,
            _editorService,
            _editorOptions,
            _fileSystem,
            SchemaLayer.Descendant,
            annotationType,
            annotationKey,
            Force,
            !Yes);
    }
}

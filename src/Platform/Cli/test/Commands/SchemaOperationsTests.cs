using System;
using System.Collections.Generic;
using System.IO.Abstractions;
using System.IO.Abstractions.TestingHelpers;
using System.Linq;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using _42.CLI.Toolkit.Output;
using _42.Platform.Cli.Commands;
using _42.Platform.Cli.Commands.Schemas;
using _42.Platform.Cli.Configuration;
using _42.Platform.Cli.Output;
using _42.Platform.Cli.Services;
using _42.Platform.Storyteller.Sdk;
using McMaster.Extensions.CommandLineUtils;
using Microsoft.Extensions.DependencyInjection;
using Moq;
using Moq.Language.Flow;
using Newtonsoft.Json.Linq;
using Shouldly;
using Xunit;

namespace _42.Platform.Cli.UnitTests.Commands;

// How the schema commands report a refusal of the API (424-69): the server's message and code of an ErrorResponse,
// the configurations of a failed compliance check, and the text of the exception when there is no message. A lost
// concurrency race (424-76) prints the server's message and its code on every layer, also on the save of edit. A save of
// edit that fails keeps the edited document in a file.
public class SchemaOperationsTests
{
    // the OpenAPI descriptions the SDK puts in the message of the exception, which the output must not show
    private const string BadRequest = "The request is not well formed.";
    private const string BadRequestDescendantType = "The request is not well formed, or the descendant type cannot descend from the annotation key (ErrorCode InvalidKey).";

    // The 409 of a PUT and of a restore is read as a SchemaValidationErrorResponse, also when the server sent the
    // ErrorResponse of a lost race; the 409 of a DELETE as an ErrorResponse.
    private const string WriteConflict = "Existing configurations are not compliant with the provided schema. A concurrent modification is returned as ErrorResponse.";
    private const string DeleteConflict = "A concurrent modification prevented the deletion.";
    private const string RestoreConflict = "Stored configurations of the view do not comply with the version (force=true restores it anyway), or the schema was changed concurrently too many times (ErrorCode Conflict), and the request can be repeated.";
    private const string RestoreConflictOfAnnotation = "Stored configurations do not comply with the version (force=true restores it anyway), the annotation is deleted (ErrorCode AnnotationDeleted), or the schema was changed concurrently too many times (ErrorCode Conflict), and the request can be repeated.";

    private const string CannotDescend = "The type rst cannot descend from exe.s.r.c, so it has no descendant-type schema there.";
    private const string InvalidSchema = "Invalid JSON Schema: Error converting value 5 to type 'JsonObjectType'. Path 'type'.";
    private const string NotCompliant = "One or more existing configurations are not compliant with the provided schema.";

    // the message of SchemaConcurrencyException, which the API sends with ErrorCode Conflict
    private const string ConcurrentChange = "Failed to change the schema for exe in project 'proj1' and view 'default' after multiple retries (3) due to concurrent modifications.";
    private const string ConflictCode = "Conflict";

    private static readonly string[] NonCompliantLines =
    [
        $"! {NotCompliant}",
        "exe.northwind.invoicing.prod (default)",
        "  #/currency: PropertyRequired",
    ];

    private static readonly string[] LostRaceLines = [$"! {ConcurrentChange}", $"Error code: {ConflictCode}"];

    private readonly AnnotationCommandFixture _fixture = new();
    private readonly Mock<ISchemasApiClient> _api = new(MockBehavior.Strict);
    private readonly Mock<IEditorService> _editor = new(MockBehavior.Strict);
    private readonly MockFileSystem _fileSystem = new();

    private IReadOnlyList<string> Lines => _fixture.Console.Lines;

    [Fact]
    public async Task DescendantSet_TypeThatCannotDescend_PrintsTheMessageAndTheCode()
    {
        _api
            .Setup(api => api.SetDescendantTypeSchemaAsync("org1", "proj1", "default", "exe.s.r.c", "rst", false, It.IsAny<object>()))
            .ThrowsAsync(Error(400, BadRequestDescendantType, CannotDescend, "InvalidKey"));
        var fileSystem = new MockFileSystem(new Dictionary<string, MockFileData>
        {
            ["x.json"] = new("""{ "type": "object" }"""),
        });
        var command = new SchemaDescendantSetCommand(_fixture.Console.Object, _fixture.Context.Object, _api.Object, fileSystem)
        {
            AnnotationKey = "exe.s.r.c",
            AnnotationType = "rst",
            ImportFilePath = "x.json",
        };

        var exitCode = await command.OnExecuteAsync();

        exitCode.ShouldBe(ExitCodes.ERROR_WRONG_INPUT);
        Lines.ShouldBe([$"! {CannotDescend}", "Error code: InvalidKey"]);
        ShouldNotDumpTheException();
    }

    [Theory]
    [InlineData(nameof(SchemaLayer.Type))]
    [InlineData(nameof(SchemaLayer.Annotation))]
    [InlineData(nameof(SchemaLayer.Descendant))]
    public async Task Set_SchemaTheServerCannotParse_PrintsTheMessage(string layerName)
    {
        var layer = Enum.Parse<SchemaLayer>(layerName);
        SetupSet(layer).ThrowsAsync(Error(400, BadRequest, InvalidSchema));

        var exitCode = await Set(layer);

        exitCode.ShouldBe(ExitCodes.ERROR_WRONG_INPUT);
        Lines.ShouldBe([$"! {InvalidSchema}"]);
        ShouldNotDumpTheException();
    }

    [Theory]
    [InlineData(nameof(SchemaLayer.Type))]
    [InlineData(nameof(SchemaLayer.Annotation))]
    [InlineData(nameof(SchemaLayer.Descendant))]
    public async Task Edit_SaveOfASchemaTheServerCannotParse_PrintsTheMessage(string layerName)
    {
        var layer = Enum.Parse<SchemaLayer>(layerName);
        SetupGet(layer).ReturnsAsync(StoredSchema());
        SetupEditor();
        SetupSet(layer).ThrowsAsync(Error(400, BadRequest, InvalidSchema));

        var exitCode = await Edit(layer);

        exitCode.ShouldBe(ExitCodes.ERROR_WRONG_INPUT);
        Lines.ShouldBe([$"! {InvalidSchema}", KeptEditLine(layer)]);
        ShouldNotDumpTheException();
    }

    [Fact]
    public async Task DescendantEdit_SaveOfATypeThatCannotDescend_PrintsTheMessageAndTheCode()
    {
        // the reads take any pair, so a schema stored before 424-59 opens, and only its save is refused
        SetupGet(SchemaLayer.Descendant, "exe.s.r.c", "rst").ReturnsAsync(StoredSchema());
        SetupEditor();
        _api
            .Setup(api => api.SetDescendantTypeSchemaAsync("org1", "proj1", "default", "exe.s.r.c", "rst", false, It.IsAny<object>()))
            .ThrowsAsync(Error(400, BadRequestDescendantType, CannotDescend, "InvalidKey"));

        var exitCode = await Edit(SchemaLayer.Descendant, "exe.s.r.c", "rst");

        exitCode.ShouldBe(ExitCodes.ERROR_WRONG_INPUT);
        Lines.ShouldBe([$"! {CannotDescend}", "Error code: InvalidKey", KeptEditLine(SchemaLayer.Descendant, "exe.s.r.c", "rst")]);
        ShouldNotDumpTheException();
    }

    // The schema writes declare no 404 today, so the case of a 404 only pins the mapping of 424-69 (as in
    // ConfigPatchCommand) for a write that declares it; an undeclared 404 is in the theory below. 424-215 (D2): a 403 is
    // 44 and a 500 a failure of the service (3), not a crash.
    [Theory]
    [InlineData(400, ExitCodes.ERROR_WRONG_INPUT)]
    [InlineData(404, ExitCodes.ERROR_WRONG_INPUT)]
    [InlineData(409, ExitCodes.ERROR_WRONG_INPUT)]
    [InlineData(403, ExitCodes.WARNING_UNAUTHORIZED_ACCESS)]
    [InlineData(500, ExitCodes.ERROR_SERVICE_FAILURE)]
    public async Task Set_ErrorResponseWithAMessage_PrintsTheMessage(int statusCode, int expectedExitCode)
    {
        SetupSet(SchemaLayer.Type).ThrowsAsync(Error(statusCode, BadRequest, "The server refused it.", "SomeCode"));

        var exitCode = await Set(SchemaLayer.Type);

        exitCode.ShouldBe(expectedExitCode);
        Lines.ShouldBe(["! The server refused it.", "Error code: SomeCode"]);
    }

    // 424-215: the message of the body when the client kept it as text, else the status; never the text of the exception,
    // and a rejected request is 2, not a crash.
    [Theory]
    [InlineData("undeclared 404", "! The request failed with 404 NotFound.")]
    [InlineData("undeclared 413", "! Too large.")]
    [InlineData("no result", "! The request failed with 400 BadRequest.")]
    [InlineData("blank message", "! The request failed with 400 BadRequest.", "Error code: InvalidKey")]
    public async Task Set_ErrorWithoutAMessage_PrintsTheStatus(string kind, params string[] expectedLines)
    {
        var headers = new Dictionary<string, IEnumerable<string>>();
        ApiException exception = kind switch
        {
            "undeclared 404" => new ApiException("The HTTP status code of the response was not expected (404).", 404, string.Empty, headers, null),
            "undeclared 413" => new ApiException("The HTTP status code of the response was not expected (413).", 413, """{"Message":"Too large."}""", headers, null),
            "no result" => new ApiException<ErrorResponse>(BadRequest, 400, string.Empty, headers, null!, null),
            _ => new ApiException<ErrorResponse>(BadRequest, 400, string.Empty, headers, new ErrorResponse { Message = " ", ErrorCode = "InvalidKey" }, null),
        };
        SetupSet(SchemaLayer.Type).ThrowsAsync(exception);

        var exitCode = await Set(SchemaLayer.Type);

        exitCode.ShouldBe(ExitCodes.ERROR_WRONG_INPUT);
        Lines.ShouldBe(expectedLines);
        ShouldNotDumpTheException();
    }

    [Theory]
    [InlineData(nameof(SchemaLayer.Type))]
    [InlineData(nameof(SchemaLayer.Annotation))]
    [InlineData(nameof(SchemaLayer.Descendant))]
    public async Task Set_FailedComplianceCheck_ListsTheConfigurations(string layerName)
    {
        var layer = Enum.Parse<SchemaLayer>(layerName);
        SetupSet(layer).ThrowsAsync(NonCompliant());

        var exitCode = await Set(layer);

        exitCode.ShouldBe(ExitCodes.ERROR_WRONG_INPUT);
        Lines.ShouldBe(NonCompliantLines);
    }

    [Theory]
    [InlineData(nameof(SchemaLayer.Type))]
    [InlineData(nameof(SchemaLayer.Annotation))]
    [InlineData(nameof(SchemaLayer.Descendant))]
    public async Task Edit_FailedComplianceCheckOnSave_ListsTheConfigurations(string layerName)
    {
        var layer = Enum.Parse<SchemaLayer>(layerName);
        SetupGet(layer).ReturnsAsync(StoredSchema());
        SetupEditor();
        SetupSet(layer).ThrowsAsync(NonCompliant());

        var exitCode = await Edit(layer);

        exitCode.ShouldBe(ExitCodes.ERROR_WRONG_INPUT);
        Lines.ShouldBe([.. NonCompliantLines, KeptEditLine(layer)]);
    }

    // A lost concurrency race (424-76): the server sends an ErrorResponse with ErrorCode Conflict, but the SDK reads
    // every 409 of a PUT as a SchemaValidationErrorResponse. It has a message and no entries, so TryWrite leaves it to
    // WriteApiError, which prints the message and the code with the exit code of the status (424-215).
    [Theory]
    [InlineData(nameof(SchemaLayer.Type))]
    [InlineData(nameof(SchemaLayer.Annotation))]
    [InlineData(nameof(SchemaLayer.Descendant))]
    public async Task Set_ConcurrentChange_PrintsTheServerMessageAndTheCode(string layerName)
    {
        var layer = Enum.Parse<SchemaLayer>(layerName);
        SetupSet(layer).ThrowsAsync(LostRace(WriteConflict, ConflictCode));

        var exitCode = await Set(layer);

        exitCode.ShouldBe(ExitCodes.ERROR_WRONG_INPUT);
        Lines.ShouldBe(LostRaceLines);
        ShouldNotDumpTheException(WriteConflict);
    }

    // An API before 424-76 sends the lost race without a code: the message alone.
    [Theory]
    [InlineData(nameof(SchemaLayer.Type))]
    [InlineData(nameof(SchemaLayer.Annotation))]
    [InlineData(nameof(SchemaLayer.Descendant))]
    public async Task Set_ConcurrentChangeWithoutACode_PrintsTheServerMessage(string layerName)
    {
        var layer = Enum.Parse<SchemaLayer>(layerName);
        SetupSet(layer).ThrowsAsync(LostRace(WriteConflict, errorCode: null));

        var exitCode = await Set(layer);

        exitCode.ShouldBe(ExitCodes.ERROR_WRONG_INPUT);
        Lines.ShouldBe([$"! {ConcurrentChange}"]);
        ShouldNotDumpTheException(WriteConflict);
    }

    [Theory]
    [InlineData(nameof(SchemaLayer.Type))]
    [InlineData(nameof(SchemaLayer.Annotation))]
    [InlineData(nameof(SchemaLayer.Descendant))]
    public async Task Edit_ConcurrentChangeOnSave_PrintsTheServerMessageAndTheCode(string layerName)
    {
        var layer = Enum.Parse<SchemaLayer>(layerName);
        var calls = new List<string>();
        JObject? sent = null;
        SetupGet(layer).Callback(() => calls.Add("get")).ReturnsAsync(StoredSchema());
        SetupEditor(() => calls.Add("edit"));
        SetupSet(layer)
            .Callback(new InvocationAction(invocation =>
            {
                calls.Add("put");
                sent = invocation.Arguments.OfType<JObject>().Single();
            }))
            .ThrowsAsync(LostRace(WriteConflict, ConflictCode));

        var exitCode = await Edit(layer);

        exitCode.ShouldBe(ExitCodes.ERROR_WRONG_INPUT);
        Lines.ShouldBe([.. LostRaceLines, KeptEditLine(layer)]);
        ShouldNotDumpTheException(WriteConflict);
        calls.ShouldBe(["get", "edit", "put"]);
        JToken.DeepEquals(sent, EditedSchema()).ShouldBeTrue();
    }

    // The command of the kept edit repeats --force, else the compliance check that the user skipped would refuse it.
    [Fact]
    public async Task Edit_ConcurrentChangeOnAForcedSave_KeepsTheEditWithForce()
    {
        SetupGet(SchemaLayer.Type).ReturnsAsync(StoredSchema());
        SetupEditor();
        SetupSet(SchemaLayer.Type, force: true).ThrowsAsync(LostRace(WriteConflict, ConflictCode));

        var exitCode = await Edit(SchemaLayer.Type, force: true);

        exitCode.ShouldBe(ExitCodes.ERROR_WRONG_INPUT);
        Lines.ShouldBe([.. LostRaceLines, $"{KeptEditLine(SchemaLayer.Type)} -f"]);
    }

    // A 401 and a network error are reported by the top level, after the edit is kept.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Edit_SaveThatNeverReachedTheSchema_KeepsTheEditAndThrows(bool unauthorized)
    {
        Exception failure = unauthorized ? AnnotationCommandFixture.Error(401) : new HttpRequestException("No such host is known.");
        SetupGet(SchemaLayer.Type).ReturnsAsync(StoredSchema());
        SetupEditor();
        SetupSet(SchemaLayer.Type).ThrowsAsync(failure);

        (await Should.ThrowAsync<Exception>(() => Edit(SchemaLayer.Type))).ShouldBeSameAs(failure);

        Lines.ShouldBe([KeptEditLine(SchemaLayer.Type)]);
    }

    [Fact]
    public async Task Edit_Saved_KeepsNoFile()
    {
        SetupGet(SchemaLayer.Type).ReturnsAsync(StoredSchema());
        SetupEditor();
        SetupSet(SchemaLayer.Type).ReturnsAsync(new ConfigurationSchema { Version = 2, Content = EditedSchema() });

        var exitCode = await Edit(SchemaLayer.Type);

        exitCode.ShouldBe(ExitCodes.SUCCESS);
        Lines.ShouldBe(["! Schema for 'exe' has been saved (version 2)."]);
        _fileSystem.AllFiles.ShouldBeEmpty();
    }

    // The failure of the save stays the outcome when the edit cannot be kept either.
    [Fact]
    public async Task Edit_FailedSaveWhoseEditCannotBeKept_SaysSo()
    {
        var files = new Mock<IFileSystem>();
        files.Setup(fileSystem => fileSystem.Path).Returns(_fileSystem.Path);
        files
            .Setup(fileSystem => fileSystem.File.WriteAllText(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<Encoding>()))
            .Throws(new UnauthorizedAccessException("Access is denied."));
        SetupGet(SchemaLayer.Type).ReturnsAsync(StoredSchema());
        SetupEditor();
        SetupSet(SchemaLayer.Type).ThrowsAsync(LostRace(WriteConflict, ConflictCode));

        var exitCode = await Edit(SchemaLayer.Type, fileSystem: files.Object);

        exitCode.ShouldBe(ExitCodes.ERROR_WRONG_INPUT);
        Lines.ShouldBe([.. LostRaceLines, "! Your edit could not be kept in a file: Access is denied."]);
    }

    // D2 of the CLI test cases (SCH-DEF-02, SCH-DEF-03): a Reader, or a machine without Schema.Write.
    [Theory]
    [InlineData(nameof(SchemaLayer.Type))]
    [InlineData(nameof(SchemaLayer.Annotation))]
    [InlineData(nameof(SchemaLayer.Descendant))]
    public async Task Set_Forbidden_IsUnauthorizedWithTheServerMessage(string layerName)
    {
        var layer = Enum.Parse<SchemaLayer>(layerName);
        SetupSet(layer).ThrowsAsync(AnnotationCommandFixture.MissingScope("Schema.Write"));

        var exitCode = await Set(layer);

        exitCode.ShouldBe(ExitCodes.WARNING_UNAUTHORIZED_ACCESS);
        Lines.ShouldBe([$"! {AnnotationCommandFixture.MissingScopeMessage("Schema.Write")}", "Error code: AccessDenied"]);
    }

    [Fact]
    public async Task Set_Unauthorized_LeavesTheOperation()
    {
        SetupSet(SchemaLayer.Type).ThrowsAsync(AnnotationCommandFixture.Error(401));

        var exception = await Should.ThrowAsync<ApiException>(() => Set(SchemaLayer.Type));

        exception.StatusCode.ShouldBe(401);
        Lines.ShouldBeEmpty();
    }

    [Fact]
    public async Task Get_BadRequest_PrintsTheMessage()
    {
        _api
            .Setup(api => api.GetConfigurationSchemaAsync("org1", "proj1", "default", "xyz"))
            .ThrowsAsync(Error(400, BadRequest, "Invalid annotation type: xyz"));

        var exitCode = await SchemaOperations.GetAsync(
            _fixture.Console.Object,
            _api.Object,
            _fixture.Context.Object,
            SchemaLayer.Type,
            "xyz",
            null,
            null);

        exitCode.ShouldBe(ExitCodes.ERROR_WRONG_INPUT);
        Lines.ShouldBe(["! Invalid annotation type: xyz"]);
    }

    [Fact]
    public async Task Get_NotFound_KeepsItsOwnSentence()
    {
        _api
            .Setup(api => api.GetConfigurationSchemaAsync("org1", "proj1", "default", "exe"))
            .ThrowsAsync(Error(404, "The schema has not been found.", "Schema not found."));

        var exitCode = await SchemaOperations.GetAsync(
            _fixture.Console.Object,
            _api.Object,
            _fixture.Context.Object,
            SchemaLayer.Type,
            "exe",
            null,
            null);

        exitCode.ShouldBe(ExitCodes.ERROR_WRONG_INPUT);
        Lines.ShouldBe(["The schema for 'exe' has not been found."]);
    }

    [Theory]
    [InlineData(nameof(SchemaLayer.Type))]
    [InlineData(nameof(SchemaLayer.Annotation))]
    [InlineData(nameof(SchemaLayer.Descendant))]
    public async Task Delete_ConcurrentChange_PrintsTheMessageAndTheCode(string layerName)
    {
        var layer = Enum.Parse<SchemaLayer>(layerName);
        var (type, key) = Target(layer);
        SetupDelete(layer).ThrowsAsync(Error(409, DeleteConflict, ConcurrentChange, ConflictCode));

        var exitCode = await SchemaOperations.DeleteAsync(
            _fixture.Console.Object,
            _api.Object,
            _fixture.Context.Object,
            layer,
            type,
            key);

        exitCode.ShouldBe(ExitCodes.ERROR_WRONG_INPUT);
        Lines.ShouldBe(LostRaceLines);
        ShouldNotDumpTheException(DeleteConflict);
    }

    // 424-221: schema type|annotation|descendant restore … --version N [-f|--force], through each command. Restored is 0,
    // nothing changed 42, and the subject is named as the other schema commands name it.
    [Theory]
    [InlineData(nameof(SchemaLayer.Type), "'exe'")]
    [InlineData(nameof(SchemaLayer.Annotation), "'rst.invoicing'")]
    [InlineData(nameof(SchemaLayer.Descendant), "'exe' under 'rst.invoicing'")]
    public async Task Restore_Restored_NamesTheNewVersion(string layerName, string subject)
    {
        var layer = Enum.Parse<SchemaLayer>(layerName);
        SetupRestore(layer, 2, false).ReturnsAsync(ConfigRestoreCommandTests.Result(VersionRestoreResultOutcome.Restored, 2, 4));

        var exitCode = await RestoreCommand(layer, 2, false).OnExecuteAsync();

        exitCode.ShouldBe(ExitCodes.SUCCESS);
        Lines.ShouldBe([$"! Restored v2 of the schema for {subject} as v4."]);
    }

    [Theory]
    [InlineData(nameof(SchemaLayer.Type), "'exe'")]
    [InlineData(nameof(SchemaLayer.Annotation), "'rst.invoicing'")]
    [InlineData(nameof(SchemaLayer.Descendant), "'exe' under 'rst.invoicing'")]
    public async Task Restore_CurrentVersion_IsAlreadyCurrent(string layerName, string subject)
    {
        var layer = Enum.Parse<SchemaLayer>(layerName);
        SetupRestore(layer, 4, false).ReturnsAsync(ConfigRestoreCommandTests.Result(VersionRestoreResultOutcome.Unchanged, 4, 4));

        var exitCode = await RestoreCommand(layer, 4, false).OnExecuteAsync();

        exitCode.ShouldBe(ExitCodes.WARNING_NO_WORK_NEEDED);
        Lines.ShouldBe([$"! v4 is already the current version of the schema for {subject}."]);
    }

    [Theory]
    [InlineData(nameof(SchemaLayer.Type), "'exe'")]
    [InlineData(nameof(SchemaLayer.Annotation), "'rst.invoicing'")]
    [InlineData(nameof(SchemaLayer.Descendant), "'exe' under 'rst.invoicing'")]
    public async Task Restore_VersionWithTheCurrentContent_ChangesNothing(string layerName, string subject)
    {
        var layer = Enum.Parse<SchemaLayer>(layerName);
        SetupRestore(layer, 1, false).ReturnsAsync(ConfigRestoreCommandTests.Result(VersionRestoreResultOutcome.Unchanged, 1, 4));

        var exitCode = await RestoreCommand(layer, 1, false).OnExecuteAsync();

        exitCode.ShouldBe(ExitCodes.WARNING_NO_WORK_NEEDED);
        Lines.ShouldBe([$"! v1 equals the current version v4 of the schema for {subject}; nothing changed."]);
    }

    [Theory]
    [InlineData(nameof(SchemaLayer.Type))]
    [InlineData(nameof(SchemaLayer.Annotation))]
    [InlineData(nameof(SchemaLayer.Descendant))]
    public async Task Restore_Force_IsPassedThrough(string layerName)
    {
        var layer = Enum.Parse<SchemaLayer>(layerName);
        SetupRestore(layer, 1, true).ReturnsAsync(ConfigRestoreCommandTests.Result(VersionRestoreResultOutcome.Restored, 1, 5));

        var exitCode = await RestoreCommand(layer, 1, true).OnExecuteAsync();

        exitCode.ShouldBe(ExitCodes.SUCCESS);
        Lines.ShouldBe([$"! Restored v1 of the schema for {SchemaOperations.Describe(layer, Target(layer).Type, Target(layer).Key)} as v5."]);
    }

    [Theory]
    [InlineData(nameof(SchemaLayer.Type))]
    [InlineData(nameof(SchemaLayer.Annotation))]
    [InlineData(nameof(SchemaLayer.Descendant))]
    public async Task Restore_WithoutVersion_SaysSoBeforeAnyCall(string layerName)
    {
        var exitCode = await RestoreCommand(Enum.Parse<SchemaLayer>(layerName), null, false).OnExecuteAsync();

        exitCode.ShouldBe(ExitCodes.ERROR_WRONG_INPUT);
        Lines.ShouldBe([$"! {VersionRestoreConsole.MissingVersionMessage}"]);
        _api.VerifyNoOtherCalls();
    }

    [Theory]
    [InlineData(nameof(SchemaLayer.Type))]
    [InlineData(nameof(SchemaLayer.Annotation))]
    [InlineData(nameof(SchemaLayer.Descendant))]
    public async Task Restore_NegativeVersion_SaysSoBeforeAnyCall(string layerName)
    {
        var exitCode = await RestoreCommand(Enum.Parse<SchemaLayer>(layerName), -3, false).OnExecuteAsync();

        exitCode.ShouldBe(ExitCodes.ERROR_WRONG_INPUT);
        Lines.ShouldBe(["! The version to restore cannot be negative, not -3; 'versions' lists them."]);
        _api.VerifyNoOtherCalls();
    }

    [Theory]
    [InlineData(nameof(SchemaLayer.Type))]
    [InlineData(nameof(SchemaLayer.Annotation))]
    [InlineData(nameof(SchemaLayer.Descendant))]
    public async Task Restore_FailedComplianceCheck_ListsTheConfigurations(string layerName)
    {
        var layer = Enum.Parse<SchemaLayer>(layerName);
        SetupRestore(layer, 1, false).ThrowsAsync(new ApiException<SchemaValidationErrorResponse>(
            "Configurations do not comply with the version.",
            409,
            string.Empty,
            new Dictionary<string, IEnumerable<string>>(),
            new SchemaValidationErrorResponse
            {
                Message = "One or more existing configurations are not compliant with the provided schema.",
                Errors = [new SchemaValidationErrorDetail { AnnotationKey = "exe.northwind.invoicing.prod", ViewName = "default", Errors = ["#/req: PropertyRequired"] }],
            },
            null));

        var exitCode = await RestoreCommand(layer, 1, false).OnExecuteAsync();

        exitCode.ShouldBe(ExitCodes.ERROR_WRONG_INPUT);
        Lines.ShouldBe(
        [
            "! One or more existing configurations are not compliant with the provided schema.",
            "exe.northwind.invoicing.prod (default)",
            "  #/req: PropertyRequired",
        ]);
    }

    [Theory]
    [InlineData(nameof(SchemaLayer.Type))]
    [InlineData(nameof(SchemaLayer.Annotation))]
    [InlineData(nameof(SchemaLayer.Descendant))]
    public async Task Restore_ConcurrentChange_PrintsTheMessageAndTheCode(string layerName)
    {
        var layer = Enum.Parse<SchemaLayer>(layerName);
        var description = layer == SchemaLayer.Type ? RestoreConflict : RestoreConflictOfAnnotation;
        SetupRestore(layer, 1, false).ThrowsAsync(LostRace(description, ConflictCode));

        var exitCode = await RestoreCommand(layer, 1, false).OnExecuteAsync();

        exitCode.ShouldBe(ExitCodes.ERROR_WRONG_INPUT);
        Lines.ShouldBe(LostRaceLines);
        ShouldNotDumpTheException(description);
    }

    [Theory]
    [InlineData(nameof(SchemaLayer.Type))]
    [InlineData(nameof(SchemaLayer.Annotation))]
    [InlineData(nameof(SchemaLayer.Descendant))]
    public async Task Restore_UnknownVersion_PrintsTheMessageAndTheCode(string layerName)
    {
        var layer = Enum.Parse<SchemaLayer>(layerName);
        SetupRestore(layer, 9, false).ThrowsAsync(Error(404, "The version was never written or has expired (ErrorCode VersionNotFound).", "The version 9 does not exist or has expired.", "VersionNotFound"));

        var exitCode = await RestoreCommand(layer, 9, false).OnExecuteAsync();

        exitCode.ShouldBe(ExitCodes.ERROR_WRONG_INPUT);
        Lines.ShouldBe(["! The version 9 does not exist or has expired.", "Error code: VersionNotFound"]);
        ShouldNotDumpTheException();
    }

    [Fact]
    public async Task DescendantRestore_TypeThatCannotDescend_PrintsTheMessageAndTheCode()
    {
        _api
            .Setup(api => api.RestoreDescendantTypeSchemaVersionAsync("org1", "proj1", "default", "exe.s.r.c", "rst", 1, true, It.IsAny<CancellationToken>()))
            .ThrowsAsync(Error(400, BadRequestDescendantType, CannotDescend, "InvalidKey"));
        var command = new SchemaDescendantRestoreCommand(_fixture.Console.Object, _fixture.Context.Object, _api.Object)
        {
            AnnotationKey = "exe.s.r.c",
            AnnotationType = "rst",
            Version = 1,
            Force = true,
        };

        var exitCode = await command.OnExecuteAsync();

        exitCode.ShouldBe(ExitCodes.ERROR_WRONG_INPUT);
        Lines.ShouldBe([$"! {CannotDescend}", "Error code: InvalidKey"]);
        ShouldNotDumpTheException();
    }

    [Fact]
    public async Task Restore_Unauthorized_LeavesTheOperation()
    {
        SetupRestore(SchemaLayer.Type, 1, false).ThrowsAsync(AnnotationCommandFixture.Error(401));

        var exception = await Should.ThrowAsync<ApiException>(() => RestoreCommand(SchemaLayer.Type, 1, false).OnExecuteAsync());

        exception.StatusCode.ShouldBe(401);
        Lines.ShouldBeEmpty();
    }

    [Fact]
    public void Restore_OptionsAreParsed()
    {
        var type = ParseRestore<SchemaTypeCommand, SchemaTypeRestoreCommand>("restore", "exe", "--version", "2", "-f");
        type.AnnotationType.ShouldBe("exe");
        type.Version.ShouldBe(2);
        type.Force.ShouldBeTrue();

        var annotation = ParseRestore<SchemaAnnotationCommand, SchemaAnnotationRestoreCommand>("restore", "rst.invoicing", "--version", "3", "--force", "-v", "staging");
        annotation.AnnotationKey.ShouldBe("rst.invoicing");
        annotation.Version.ShouldBe(3);
        annotation.Force.ShouldBeTrue();
        annotation.ViewName.ShouldBe("staging");

        var descendant = ParseRestore<SchemaDescendantCommand, SchemaDescendantRestoreCommand>("restore", "rst.invoicing", "unt", "--version", "1");
        descendant.AnnotationKey.ShouldBe("rst.invoicing");
        descendant.AnnotationType.ShouldBe("unt");
        descendant.Version.ShouldBe(1);
        descendant.Force.ShouldBeFalse();
    }

    // An ErrorResponse as the SDK throws it: the message of the exception is the OpenAPI description of the status.
    private static ApiException<ErrorResponse> Error(int statusCode, string description, string message, string? errorCode = null)
    {
        return new ApiException<ErrorResponse>(
            description,
            statusCode,
            string.Empty,
            new Dictionary<string, IEnumerable<string>>(),
            new ErrorResponse { Message = message, ErrorCode = errorCode },
            null);
    }

    // A lost race of a PUT or a restore as the SDK throws it: the result has the server's message, the code when the API
    // sends one, and no entries.
    private static ApiException<SchemaValidationErrorResponse> LostRace(string description, string? errorCode)
    {
        return new ApiException<SchemaValidationErrorResponse>(
            description,
            409,
            string.Empty,
            new Dictionary<string, IEnumerable<string>>(),
            new SchemaValidationErrorResponse { Message = ConcurrentChange, ErrorCode = errorCode },
            null);
    }

    // A failed compliance check of a PUT: the message and one configuration that does not comply.
    private static ApiException<SchemaValidationErrorResponse> NonCompliant()
    {
        return new ApiException<SchemaValidationErrorResponse>(
            WriteConflict,
            409,
            string.Empty,
            new Dictionary<string, IEnumerable<string>>(),
            new SchemaValidationErrorResponse
            {
                Message = NotCompliant,
                Errors =
                [
                    new SchemaValidationErrorDetail
                    {
                        AnnotationKey = "exe.northwind.invoicing.prod",
                        ViewName = "default",
                        Errors = ["#/currency: PropertyRequired"],
                    },
                ],
            },
            null);
    }

    private static ConfigurationSchema StoredSchema()
    {
        return new ConfigurationSchema { Version = 1, Content = new JObject { ["type"] = "object" } };
    }

    // the document the editor returns, which differs from the stored one
    private static JObject EditedSchema()
    {
        return new JObject { ["type"] = 5 };
    }

    private static (string? Type, string? Key) Target(SchemaLayer layer)
    {
        return layer switch
        {
            SchemaLayer.Type => ("exe", null),
            SchemaLayer.Annotation => (null, "rst.invoicing"),
            _ => ("exe", "rst.invoicing"),
        };
    }

    // The one file that holds the edited document, and the line that names it with the command that saves it.
    private string KeptEditLine(SchemaLayer layer, string? key = null, string? type = null)
    {
        var path = _fileSystem.AllFiles.ShouldHaveSingleItem();
        JToken.DeepEquals(JObject.Parse(_fileSystem.File.ReadAllText(path)), EditedSchema()).ShouldBeTrue();
        var target = Target(layer);
        key ??= target.Key;
        type ??= target.Type;
        var command = layer switch
        {
            SchemaLayer.Type => $"type set {type}",
            SchemaLayer.Annotation => $"annotation set {key}",
            _ => $"descendant set {key} {type}",
        };

        return $"Your edit is in {path}. To save it over the current schema: sform story schema {command} -i \"{path}\" -p org1.proj1 -v default";
    }

    private void ShouldNotDumpTheException(string description = BadRequest)
    {
        Lines.ShouldNotContain(line => line.Contains("Error occurred:"));
        Lines.ShouldNotContain(line => line.Contains("Status: "));
        Lines.ShouldNotContain(line => line.Contains(description));
    }

    private ISetup<ISchemasApiClient, Task<VersionRestoreResult>> SetupRestore(SchemaLayer layer, int version, bool force)
    {
        var (type, key) = Target(layer);

        return layer switch
        {
            SchemaLayer.Type => _api.Setup(api => api.RestoreSchemaVersionAsync("org1", "proj1", "default", type!, version, force, It.IsAny<CancellationToken>())),
            SchemaLayer.Annotation => _api.Setup(api => api.RestoreAnnotationSchemaVersionAsync("org1", "proj1", "default", key!, version, force, It.IsAny<CancellationToken>())),
            _ => _api.Setup(api => api.RestoreDescendantTypeSchemaVersionAsync("org1", "proj1", "default", key!, type!, version, force, It.IsAny<CancellationToken>())),
        };
    }

    // The restore command of the layer, as the user types it: schema type|annotation|descendant restore.
    private BaseContextCommand RestoreCommand(SchemaLayer layer, int? version, bool force)
    {
        var (type, key) = Target(layer);

        return layer switch
        {
            SchemaLayer.Type => new SchemaTypeRestoreCommand(_fixture.Console.Object, _fixture.Context.Object, _api.Object)
            {
                AnnotationType = type!,
                Version = version,
                Force = force,
            },
            SchemaLayer.Annotation => new SchemaAnnotationRestoreCommand(_fixture.Console.Object, _fixture.Context.Object, _api.Object)
            {
                AnnotationKey = key!,
                Version = version,
                Force = force,
            },
            _ => new SchemaDescendantRestoreCommand(_fixture.Console.Object, _fixture.Context.Object, _api.Object)
            {
                AnnotationKey = key!,
                AnnotationType = type!,
                Version = version,
                Force = force,
            },
        };
    }

    // The restore command that the group selects, as the host builds it.
    private TRestore ParseRestore<TGroup, TRestore>(params string[] args)
        where TGroup : class
        where TRestore : class
    {
        var services = new ServiceCollection()
            .AddSingleton(_fixture.Console.Object)
            .AddSingleton(_fixture.Context.Object)
            .AddSingleton(_api.Object)
            .BuildServiceProvider();
        var app = new CommandLineApplication<TGroup>(NullConsole.Singleton);
        app.Conventions.UseDefaultConventions().UseConstructorInjection(services);

        return app.Parse(args).SelectedCommand.ShouldBeOfType<CommandLineApplication<TRestore>>().Model;
    }

    private ISetup<ISchemasApiClient, Task<ConfigurationSchema>> SetupSet(SchemaLayer layer, bool force = false)
    {
        var (type, key) = Target(layer);

        return layer switch
        {
            SchemaLayer.Type => _api.Setup(api => api.SetConfigurationSchemaAsync("org1", "proj1", "default", type!, force, It.IsAny<object>())),
            SchemaLayer.Annotation => _api.Setup(api => api.SetAnnotationSchemaAsync("org1", "proj1", "default", key!, force, It.IsAny<object>())),
            _ => _api.Setup(api => api.SetDescendantTypeSchemaAsync("org1", "proj1", "default", key!, type!, force, It.IsAny<object>())),
        };
    }

    private ISetup<ISchemasApiClient, Task<ConfigurationSchema>> SetupGet(SchemaLayer layer, string? key = null, string? type = null)
    {
        var target = Target(layer);
        key ??= target.Key;
        type ??= target.Type;

        return layer switch
        {
            SchemaLayer.Type => _api.Setup(api => api.GetConfigurationSchemaAsync("org1", "proj1", "default", type!)),
            SchemaLayer.Annotation => _api.Setup(api => api.GetAnnotationSchemaAsync("org1", "proj1", "default", key!)),
            _ => _api.Setup(api => api.GetDescendantTypeSchemaAsync("org1", "proj1", "default", key!, type!)),
        };
    }

    private ISetup<ISchemasApiClient, Task> SetupDelete(SchemaLayer layer)
    {
        var (type, key) = Target(layer);

        return layer switch
        {
            SchemaLayer.Type => _api.Setup(api => api.DeleteConfigurationSchemaAsync("org1", "proj1", "default", type!)),
            SchemaLayer.Annotation => _api.Setup(api => api.DeleteAnnotationSchemaAsync("org1", "proj1", "default", key!)),
            _ => _api.Setup(api => api.DeleteDescendantTypeSchemaAsync("org1", "proj1", "default", key!, type!)),
        };
    }

    private void SetupEditor(Action? onEdit = null)
    {
        _editor
            .Setup(editor => editor.EditJsonAsync(
                It.IsAny<IExtendedConsole>(),
                It.IsAny<EditorOptions>(),
                It.IsAny<JObject>(),
                It.IsAny<string>(),
                false,
                It.IsAny<bool>()))
            .Callback(() => onEdit?.Invoke())
            .ReturnsAsync(new JsonEditResult(EditedSchema(), ExitCodes.SUCCESS));
    }

    private Task<int> Set(SchemaLayer layer)
    {
        var (type, key) = Target(layer);

        return SchemaOperations.SetAsync(
            _fixture.Console.Object,
            _api.Object,
            _fixture.Context.Object,
            layer,
            type,
            key,
            new JObject { ["type"] = 5 },
            false);
    }

    private Task<int> Edit(SchemaLayer layer, string? key = null, string? type = null, bool force = false, IFileSystem? fileSystem = null)
    {
        var target = Target(layer);

        return SchemaOperations.EditAsync(
            _fixture.Console.Object,
            _api.Object,
            _fixture.Context.Object,
            _editor.Object,
            new EditorOptions(),
            fileSystem ?? _fileSystem,
            layer,
            type ?? target.Type,
            key ?? target.Key,
            force);
    }
}

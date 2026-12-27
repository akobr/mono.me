using System;
using System.Collections.Generic;
using System.Net;
using System.Net.Http;
using System.Threading.Tasks;
using _42.Platform.Cli.Output;
using _42.Platform.Cli.UnitTests.Authentication;
using _42.Platform.Cli.UnitTests.Commands;
using _42.Platform.Storyteller.Sdk;
using Shouldly;
using Xunit;

namespace _42.Platform.Cli.UnitTests.Output;

// A feature that the deployment doesn't offer or the plan doesn't include: every way sform prints an API error adds what
// helps, and the exit code stays the one of the status.
public class FeatureRefusalTests
{
    private const string Message = "The plan of the organization 'org1' doesn't include federated machines (FederatedMachines).";
    private const string NotOfferedHint = "The operator of the platform decides this, not your project. An Administrator sees what is offered with 'sform account points get'.";
    private const string NotInPlanHint = "An Administrator sees the plan with 'sform account points get'. Every plan includes machines with an API key and secrets of the level Standard.";

    private readonly RecordingConsole _console = new RecordingConsole().UseInnerConsole(redirectedInput: false);

    [Theory]
    [InlineData(409, "FeatureNotOffered", NotOfferedHint, ExitCodes.ERROR_WRONG_INPUT)]
    [InlineData(409, "FeatureNotInPlan", NotInPlanHint, ExitCodes.ERROR_WRONG_INPUT)]
    [InlineData(403, "FeatureNotInPlan", NotInPlanHint, ExitCodes.WARNING_UNAUTHORIZED_ACCESS)]
    public void WriteApiError_AddsTheHint(int status, string errorCode, string hint, int expected)
    {
        var error = AnnotationCommandFixture.Error(status, errorCode, Message);

        _console.Object.WriteApiError(error).ShouldBe(expected);
        _console.Object.WriteApiErrorLine(error).ShouldBe(expected);

        _console.Lines.ShouldBe([$"! {Message}", $"Error code: {errorCode}", hint]);
        _console.ErrorLines.ShouldBe([Message, $"Error code: {errorCode}", hint]);
    }

    [Fact]
    public void AnyOtherCode_HasNoHint()
    {
        _console.Object.WriteApiError(AnnotationCommandFixture.Error(409, "Conflict", "Changed concurrently."));

        _console.Lines.ShouldBe(["! Changed concurrently.", "Error code: Conflict"]);
        FeatureRefusal.HintOf(null).ShouldBeNull();
    }

    // The machine's credential is right, so the general sentence and the note about the credentials would mislead.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AMachineWhoseKindLeftThePlan_SeesWhy(bool typed)
    {
        const string body = $$"""{"Message":"{{Message}}","ErrorCode":"FeatureNotInPlan"}""";

        var refusal = ApiRefusal.Of(typed
            ? AnnotationCommandFixture.Error(403, "FeatureNotInPlan", Message)
            : new ApiException("Forbidden", 403, body, new Dictionary<string, IEnumerable<string>>(), null));

        refusal.ShouldBe(new ApiRefusal(Message, "FeatureNotInPlan", MayBeTheCredentials: false, NotInPlanHint));
    }

    [Fact]
    public void WriteRefusal_OfATransfer_AddsTheHint()
    {
        _console.Object.WriteRefusal(AnnotationCommandFixture.Error(403, "FeatureNotInPlan", Message)).ShouldBe(ExitCodes.WARNING_UNAUTHORIZED_ACCESS);

        _console.Lines.ShouldBe([Message, NotInPlanHint]);
    }

    // The message of each key is in the table; the hint follows once.
    [Fact]
    public void ABulkOperation_AddsTheHintOnce()
    {
        var result = new KeyValueBulkResult
        {
            Items =
            [
                new KeyValueBulkItemResult { Key = "a", Outcome = KeyValueBulkItemResultOutcome.Failed, ErrorCode = "FeatureNotInPlan", Message = "Not in the plan." },
                new KeyValueBulkItemResult { Key = "b", Outcome = KeyValueBulkItemResultOutcome.Failed, ErrorCode = "FeatureNotInPlan", Message = "Not in the plan." },
            ],
        };

        _console.Object.WriteBulkResult(result, "protect").ShouldBe(ExitCodes.WARNING_PARTIAL_RESULT);

        _console.Tables[0].Rows[0][3].ShouldBe("Not in the plan.");
        _console.Lines[^2].ShouldStartWith("! 0 of 2 keys protected");
        _console.Lines[^1].ShouldBe(NotInPlanHint);
    }

    // The API refuses an import with such an item as a whole, also as a dry run, and names the items in the details.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ARefusedImport_NamesItsItems_AndAddsTheHintOnce(bool isDryRun)
    {
        const string body = """
            {
              "Message": "3 item(s) of the import are not valid; nothing was written.",
              "ErrorCode": "ImportInvalid",
              "Details": [
                { "Key": "db.password", "Protection": 3, "Action": 0, "ErrorCode": "FeatureNotInPlan", "Message": "The plan doesn't include the protection level 'Byok'." },
                { "Key": "api.token", "Protection": "Byok", "Action": "Create", "ErrorCode": "FeatureNotInPlan" },
                { "Key": "a b", "ErrorCode": "InvalidKey", "Message": "The key is not valid." }
              ]
            }
            """;
        var client = new KeyValuesApiClient(new HttpClient(new ScriptedHttpHandler().Respond(HttpStatusCode.BadRequest, body)));

        var refusal = await Should.ThrowAsync<ApiException>(() => client.ImportKeyValuesAsync("org1", "proj1", "default", new KeyValueDocument(), dryRun: isDryRun));
        _console.Object.WriteApiError(refusal).ShouldBe(ExitCodes.ERROR_WRONG_INPUT);

        _console.Lines.ShouldBe([
            "! 3 item(s) of the import are not valid; nothing was written.",
            "Error code: ImportInvalid",
            " - db.password: The plan doesn't include the protection level 'Byok'.",
            " - api.token: FeatureNotInPlan",
            " - a b: The key is not valid.",
            NotInPlanHint,
        ]);
    }

    // An item can also fail while the others are written.
    [Fact]
    public void AnIncompleteImport_AddsTheHint()
    {
        var result = new KeyValueImportResult
        {
            IsComplete = false,
            Items =
            [
                new KeyValueImportItemResult { Key = "a", Action = KeyValueImportItemResultAction.Create, ErrorCode = "FeatureNotOffered", Message = "Not offered." },
                new KeyValueImportItemResult { Key = "b", Action = KeyValueImportItemResultAction.Update },
            ],
        };

        _console.Object.WriteImportResult(result).ShouldBe(ExitCodes.WARNING_PARTIAL_RESULT);

        _console.Lines[^1].ShouldBe(NotOfferedHint);
    }

    // The operations whose client declares the 409 since the features: the message is printed once, never the description
    // of the status.
    [Theory]
    [InlineData("machine")]
    [InlineData("key-value")]
    [InlineData("key-value-version")]
    [InlineData("configuration")]
    [InlineData("configuration-conditional")]
    public async Task ADeclaredConflict_IsPrintedOnce(string operation)
    {
        var handler = new ScriptedHttpHandler().Respond(HttpStatusCode.Conflict, $$"""{"Message":"{{Message}}","ErrorCode":"FeatureNotOffered"}""");
        var http = new HttpClient(handler);
        Func<Task> call = operation switch
        {
            "machine" => () => new AccessApiClient(http).CreateMachineAccessAsync("org1", "proj1", new MachineAccessCreate()),
            "key-value" => () => new KeyValuesApiClient(http).GetKeyValueAsync("org1", "proj1", "default", "api.token", true),
            "key-value-version" => () => new KeyValuesApiClient(http).GetKeyValueVersionAsync("org1", "proj1", "default", "api.token", 1, true),
            "configuration" => () => new ConfigurationsApiClient(http).GetResolvedConfigurationAsync("org1", "proj1", "default", "rst.billing"),
            _ => () => new ConfigurationsApiClient(http).GetResolvedConfigurationConditionalAsync("org1", "proj1", "default", "rst.billing"),
        };

        var refusal = await Should.ThrowAsync<ApiException>(call);
        _console.Object.WriteApiError(refusal).ShouldBe(ExitCodes.ERROR_WRONG_INPUT);

        refusal.ShouldBeOfType<ApiException<ErrorResponse>>();
        _console.Lines.ShouldBe([$"! {Message}", "Error code: FeatureNotOffered", NotOfferedHint]);
    }
}

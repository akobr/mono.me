using System.Text.RegularExpressions;

using _42.Platform.Storyteller.Mcp.Authentication;
using _42.Platform.Storyteller.Mcp.Tools;
using _42.Platform.Storyteller.Mcp.UnitTests.Support;

using Microsoft.Extensions.DependencyInjection;

using ModelContextProtocol.Server;

namespace _42.Platform.Storyteller.Mcp.UnitTests;

// The tools a write consent can cover and the names this server shares with the API. The server does not reference the
// API's assemblies, so the API's side is read from its source files, as in ApiRefusalTextsTests.
public partial class WriteConsentToolSetTests
{
    private const string ApiOperationsPath = "src/Platform/Storyteller/Api.Functions/src/Security/WriteConsentOperations.cs";
    private const string ApprovalPagePath = "src/Platform/ui.admin/src/app/pages/account.ai-apps.vue";

    // The changing operations of the API each tool calls. A tool joins WriteConsentToolSet.Writes only when the API's list
    // has all of its operations; else it is offered and always refused.
    private static readonly Dictionary<string, string[]> Operations = new(StringComparer.Ordinal)
    {
        ["set_annotation"] = ["PatchAnnotation", "SetAnnotation"],
        ["create_annotations"] = ["SetAnnotationsSimple"],
        ["delete_annotation"] = ["DeleteAnnotation"],
        ["restore_annotations"] = ["RestoreAnnotations"],
        ["set_configuration"] = ["SetConfiguration"],
        ["replace_configuration"] = ["SetConfiguration", "PatchConfiguration"],
        ["patch_configuration"] = ["PatchConfiguration"],
        ["revert_configuration"] = ["RestoreConfigurationVersion"],
        ["delete_configuration"] = ["DeleteConfiguration"],
        ["set_schema"] = ["SetConfigurationSchema", "SetAnnotationSchema", "SetDescendantTypeSchema"],
        ["revert_schema"] = ["RestoreSchemaVersion", "RestoreAnnotationSchemaVersion", "RestoreDescendantTypeSchemaVersion"],
        ["set_template"] = ["SetTemplate"],
        ["replace_template"] = ["SetTemplate", "PatchTemplate"],
        ["patch_template"] = ["PatchTemplate"],
        ["revert_template"] = ["RestoreTemplateVersion"],
        ["set_key_value"] = ["SetKeyValue"],
        ["delete_key_value"] = ["DeleteKeyValue"],
    };

    [Fact]
    public void Writes_AreWriteToolsOfTheCatalog()
    {
        using var host = new McpTestHost();
        var tools = host.Services.GetServices<McpServerTool>().ToDictionary(tool => tool.ProtocolTool.Name, tool => tool.ProtocolTool);

        foreach (var name in WriteConsentToolSet.Writes)
        {
            tools.ShouldContainKey(name);
            tools[name].Annotations!.ReadOnlyHint.ShouldBe(false, name);
        }

        tools[WriteConsentToolSet.RequestWriteAccess].Annotations!.ReadOnlyHint.ShouldBe(false);
        tools[WriteConsentToolSet.RequestWriteAccess].Annotations!.DestructiveHint.ShouldBe(false);
    }

    [Fact]
    public void Writes_CallOnlyWhatTheApiAllowsUnderAConsent()
    {
        var allowed = OperationName().Matches(ReadSource(ApiOperationsPath)).Select(match => match.Groups["name"].Value).ToHashSet(StringComparer.Ordinal);

        allowed.ShouldContain("SetConfiguration");
        Operations.Keys.ShouldBe(WriteConsentToolSet.Writes, ignoreOrder: true);

        foreach (var (tool, operations) in Operations)
        {
            operations.ShouldBeSubsetOf(allowed, tool);
        }
    }

    [Theory]
    [InlineData("Backend.Core/src/Accessing/ActorRestrictions.cs", "ReadOnlyWithoutConsent", StorytellerToken.ReadOnlyWithoutConsent)]
    [InlineData("Backend.Core/src/ErrorCodes.cs", "WriteConsentRequired", ApiErrors.WriteConsentRequiredCode)]
    [InlineData("Backend.Core/src/ErrorCodes.cs", "WriteConsentNotEnough", ApiErrors.WriteConsentNotEnoughCode)]
    public void TheNames_AreTheApis(string path, string constant, string value)
    {
        var match = Regex.Match(ReadSource($"src/Platform/Storyteller/{path}"), $@"public const string {constant} = ""(?<text>[^""]*)"";");

        match.Success.ShouldBeTrue($"{constant} is not a string constant of {path}");
        match.Groups["text"].Value.ShouldBe(value);
    }

    // The router turns the dots of a page's file name into slashes: account.ai-apps.vue is /account/ai-apps.
    [Fact]
    public void TheApprovalPath_IsAPageOfTheAdminUi()
    {
        File.Exists(Path.Combine(FindRepositoryRoot(), ApprovalPagePath)).ShouldBeTrue($"{ApprovalPagePath} does not exist");
        ("/" + Path.GetFileNameWithoutExtension(ApprovalPagePath).Replace('.', '/')).ShouldBe(WriteConsentTools.ApprovalPath);
    }

    // The entries of the list itself, not the names its comments mention.
    [GeneratedRegex(@"^\s*nameof\(\w+Http\.(?<name>\w+)\),\s*$", RegexOptions.Multiline)]
    private static partial Regex OperationName();

    private static string ReadSource(string path)
    {
        return File.ReadAllText(Path.Combine(FindRepositoryRoot(), path)).ReplaceLineEndings("\n");
    }

    private static string FindRepositoryRoot()
    {
        for (var directory = new DirectoryInfo(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
        {
            if (File.Exists(Path.Combine(directory.FullName, "42.mono.slnx")))
            {
                return directory.FullName;
            }
        }

        throw new InvalidOperationException("The repository root (42.mono.slnx) was not found above the test's directory.");
    }
}

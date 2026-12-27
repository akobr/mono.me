using System.Reflection;
using System.Text.Json;

using _42.Platform.Storyteller.Api.Security;
using _42.Platform.Storyteller.Api.V1;

using Microsoft.Azure.Functions.Worker;
using Microsoft.Azure.Functions.Worker.Core.FunctionMetadata;
using Microsoft.Azure.Functions.Worker.Extensions.OpenApi;

namespace _42.Platform.Storyteller.Api.Functions.UnitTests;

// Who may call a function: every HTTP function is marked [MachineAllowed] or [UserOnly], so a new one fails here until
// somebody decides, and is closed to machines until then. OpenApiExportTests compares the marks with its own tables.
public class FunctionCallersTests
{
    // From what the worker tells the host, so a function of another assembly counts too.
    [Fact]
    public async Task EveryHttpFunction_OfTheWorker_IsMarkedOnce()
    {
        var functions = (await WorkerFunctionsAsync()).Where(function => function.IsHttp).Select(function => function.Name).ToList();
        var undecided = functions
            .Except(FunctionCallers.OfOpenApiExtension)
            .Where(name => !ApiFunctions.All.TryGetValue(name, out var method) || MarksOf(method) != 1)
            .ToList();

        functions.Count.ShouldBeGreaterThan(150);
        undecided.ShouldBeEmpty("Give each of these functions exactly one mark: [MachineAllowed] when a machine may call it, with a CheckAccessTo*Async in its handler, or [UserOnly].");
    }

    // No request starts them, so a mark would only mislead.
    [Fact]
    public async Task TimersAndQueues_HaveNoMark()
    {
        var others = (await WorkerFunctionsAsync()).Where(function => !function.IsHttp).Select(function => function.Name).ToList();

        others.ShouldNotBeEmpty();
        others.Where(name => MarksOf(ApiFunctions.All[name]) > 0).ShouldBeEmpty();
        others.Where(FunctionCallers.MayMachineCall).ShouldBeEmpty();
    }

    [Fact]
    public void MayMachineCall_OnlyTheMarkedFunctions_AndThoseOfTheOpenApiExtension()
    {
        var marked = ApiFunctions.All.Where(function => function.Value.IsDefined(typeof(MachineAllowedAttribute))).Select(function => function.Key).ToList();

        ApiFunctions.All.Keys.Where(FunctionCallers.MayMachineCall).ShouldBe(marked, ignoreOrder: true);
        FunctionCallers.OfOpenApiExtension.ShouldAllBe(name => FunctionCallers.MayMachineCall(name));
        FunctionCallers.MayMachineCall("NotAFunction").ShouldBeFalse();
        FunctionCallers.MayMachineCall(nameof(ConfigurationHttp.GetConfiguration).ToUpperInvariant()).ShouldBeFalse();
    }

    // An update of the extension that brings another function fails here.
    [Fact]
    public void OfOpenApiExtension_AreItsFunctions()
    {
        typeof(DefaultOpenApiHttpTrigger).GetMethods()
            .Select(method => method.GetCustomAttribute<FunctionAttribute>()?.Name)
            .Where(name => name is not null)
            .ShouldBe(FunctionCallers.OfOpenApiExtension, ignoreOrder: true);
    }

    [Theory]
    [InlineData(nameof(Unmarked), false)]
    [InlineData(nameof(ForUsers), false)]
    [InlineData(nameof(ForMachines), true)]
    [InlineData(nameof(WithBothMarks), false)]
    public void AdmitsMachines_OnlyWithTheMark_AndNeverNextToUserOnly(string method, bool expected)
    {
        FunctionCallers.AdmitsMachines(typeof(FunctionCallersTests).GetMethod(method, BindingFlags.NonPublic | BindingFlags.Static)!).ShouldBe(expected);
    }

    // The texts of the functions that say it in their own words; every other one gets the default.
    [Fact]
    public void MachineRefusalOf_IsTheTextOfTheMark()
    {
        var own = ApiFunctions.All.Keys
            .Where(name => FunctionCallers.MachineRefusalOf(name) != UserOnlyRoutes.MachineMessage)
            .ToDictionary(name => name, FunctionCallers.MachineRefusalOf);
        const string administrator = "Only a user with the Administrator role may call this operation; machines cannot.";

        own.ShouldBe(
            new Dictionary<string, string>
            {
                [nameof(AccessAuditHttp.GetAccessAudit)] = "Reading the access audit needs a user with the Administrator role.",
                [nameof(AccessHttp.PutAccessPoint)] = "Describing a project needs a user with the Administrator role.",
                [nameof(AccessHttp.GetProjects)] = "Listing projects needs a user.",
                [nameof(OrganizationsHttp.SetOrganizationType)] = "Changing the type of an organization needs a user with the Owner role.",
                [nameof(OrganizationsHttp.GetOrganizationFeatures)] = "Reading the features of an organization needs a user with a role on it.",
                [nameof(AnnotationsHttp.PurgeAnnotation)] = "A permanent delete needs a user with the Administrator role.",
                [nameof(ProjectSettingsHttp.SetProjectSettings)] = "Changing the project settings needs a user with the Administrator role.",
                [nameof(ProjectSettingsHttp.PatchProjectSettings)] = "Changing the project settings needs a user with the Administrator role.",
                [nameof(ViewsHttp.CreateView)] = "Managing views needs a user with the Administrator role.",
                [nameof(ViewsHttp.UpdateView)] = "Managing views needs a user with the Administrator role.",
                [nameof(ViewDeletionHttp.GetViewDeletionPreview)] = "Managing views needs a user with the Administrator role.",
                [nameof(ViewDeletionHttp.DeleteView)] = "Managing views needs a user with the Administrator role.",
                [nameof(ViewDeletionHttp.GetViewDeletion)] = "Managing views needs a user with the Administrator role.",
                [nameof(ViewDeletionHttp.RestoreView)] = "Managing views needs a user with the Administrator role.",
                [nameof(ViewDeletionHttp.PurgeView)] = "Managing views needs a user with the Administrator role.",
                [nameof(KeyValuesHttp.PurgeKeyValues)] = administrator,
                [nameof(KeyValuePolicyHttp.SetKeyValuePolicy)] = administrator,
                [nameof(KeyValuePolicyHttp.GetByokSetup)] = administrator,
                [nameof(KeyValuePolicyHttp.VerifyByok)] = administrator,
                [nameof(KeyValuePolicyHttp.RotateKeyValueKey)] = administrator,
                [nameof(KeyValuePolicyHttp.AddRecipient)] = administrator,
                [nameof(KeyValuePolicyHttp.UpdateRecipient)] = administrator,
                [nameof(KeyValuePolicyHttp.RemoveRecipient)] = administrator,
                [nameof(KeyValueUsageHttp.GetKeyValueAudit)] = administrator,
                [nameof(KeyValueUsageHttp.GetKeyValueUsage)] = administrator,
            },
            ignoreOrder: true);
        FunctionCallers.MachineRefusalOf(nameof(AccessHttp.GetAccount)).ShouldBe(UserOnlyRoutes.MachineMessage);
        FunctionCallers.MachineRefusalOf("NotAFunction").ShouldBe(UserOnlyRoutes.MachineMessage);
    }

    private static int MarksOf(MethodInfo method)
    {
        return (method.IsDefined(typeof(MachineAllowedAttribute)) ? 1 : 0) + (method.IsDefined(typeof(UserOnlyAttribute)) ? 1 : 0);
    }

    // The metadata the build generates and the worker sends to the host when it starts.
    private static async Task<IReadOnlyList<(string Name, bool IsHttp)>> WorkerFunctionsAsync()
    {
        var provider = typeof(AccessHttp).Assembly.GetTypes().Single(type => type is { IsClass: true, IsAbstract: false } && typeof(IFunctionMetadataProvider).IsAssignableFrom(type));
        var functions = await ((IFunctionMetadataProvider)Activator.CreateInstance(provider)!).GetFunctionMetadataAsync(string.Empty);
        return [.. functions.Select(function => (function.Name!, (function.RawBindings ?? []).Any(IsHttpTrigger)))];
    }

    private static bool IsHttpTrigger(string binding)
    {
        using var document = JsonDocument.Parse(binding);
        return string.Equals(document.RootElement.GetProperty("type").GetString(), "httpTrigger", StringComparison.OrdinalIgnoreCase);
    }

    private static void Unmarked()
    {
    }

    [UserOnly]
    private static void ForUsers()
    {
    }

    [MachineAllowed]
    private static void ForMachines()
    {
    }

    [MachineAllowed]
    [UserOnly]
    private static void WithBothMarks()
    {
    }
}

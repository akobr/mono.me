using System.Globalization;
using System.IO.Abstractions;
using _42.Testing.UI.Automation.Reporting.Testiny;
using _42.Testing.UI.Automation.Runtime.Settings;
using _42.Testing.UI.Automation.Runtime.TUnit;

namespace _42.Platform.UI.Admin.AutomationTests.Narration;

// Reads the steps of every case the tests link from Testiny and writes case-steps.json in the repository. Explicit: it
// runs only when a filter selects it, with Reporting:Testiny (BaseUrl, ProjectId; the recording profile has them) and
// its API key (the user secrets):
// UITESTS_PROFILE=recording dotnet run --project src/Platform/UI.Admin.AutomationTests/src -- --treenode-filter "/*/*/CaseStepsSnapshotUpdate/*"
[Explicit]
[Category(PlatformCategories.Narration)]
[Unreported]
public sealed class CaseStepsSnapshotUpdate
{
    private const string TestsFolder = "src/Platform/UI.Admin.AutomationTests/src/Tests";

    [Test]
    public async Task UpdateCaseSteps(CancellationToken cancellationToken)
    {
        var fileSystem = new FileSystem();
        var repository = NarrationTests.FindRepository(fileSystem) ?? throw new InvalidOperationException("The test assembly runs outside the repository.");
        var settings = UiAutomationSettingsLoader.Load(new UiAutomationSettingsOptions
        {
            UserSecretsAssembly = System.Reflection.Assembly.GetExecutingAssembly(),
            Profile = Environment.GetEnvironmentVariable(UiAutomationSettingsLoader.ProfileVariable) ?? "recording",
            Parameters = TestParameters.Read(),
        });

        var section = settings.Configuration.GetSection("Reporting:Testiny");
        var source = TestinyReporterProvider.Instance.CreateStepSource(new NoServices(), section);
        var projectId = long.Parse(section["ProjectId"] ?? "0", CultureInfo.InvariantCulture);

        var tests = TestNarration.Read(fileSystem, fileSystem.Path.Combine(repository, TestsFolder));
        var cases = new List<CaseStepsSnapshot.Case>();
        foreach (var (id, test) in tests.SelectMany(test => test.Cases.Select(id => (Id: id, Test: test))).DistinctBy(item => item.Id))
        {
            var steps = await source.GetStepsAsync(id, cancellationToken);
            cases.Add(new CaseStepsSnapshot.Case(id, test.Name, [.. steps.Select(step => new CaseStepsSnapshot.Step(step.Number, step.Action, step.ExpectedResult))]));
        }

        // A case without steps (or one Testiny did not answer for) keeps the last usable snapshot: nothing is written.
        await Assert.That(cases.Where(item => item.Steps.Count == 0).Select(item => $"{item.Id} ({item.Test})")).IsEmpty();

        var snapshot = new CaseStepsSnapshot(
            projectId,
            DateTimeOffset.UtcNow.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            [.. cases.OrderBy(item => long.TryParse(item.Id, NumberStyles.Integer, CultureInfo.InvariantCulture, out var number) ? number : long.MaxValue).ThenBy(item => item.Id, StringComparer.Ordinal)]);
        snapshot.Write(fileSystem, fileSystem.Path.Combine(repository, CaseStepsSnapshot.RepositoryPath));
    }

    private sealed class NoServices : IServiceProvider
    {
        public object? GetService(Type serviceType)
        {
            return null;
        }
    }
}

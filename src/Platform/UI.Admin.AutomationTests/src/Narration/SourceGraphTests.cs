using System.IO.Abstractions;
using _42.Testing.UI.Automation.Runtime.TUnit;

namespace _42.Platform.UI.Admin.AutomationTests.Narration;

// The source graph of the recording selector (SourceGraph): on sources written here, which declarations reach which, and
// over the real sources of SourceFolders, that every name binds and that a step of Automation.Shared reaches its tests.
// Plain TUnit tests, no target; the part of the real sources is skipped when the test assembly runs outside the
// repository (the sources are not at hand).
[Category(PlatformCategories.Narration)]
[Unreported]
public sealed class SourceGraphTests
{
    private const string Pages = """
        using TUnit.Core.Interfaces;

        namespace Sample.Pages;

        public interface IPage
        {
            Task OpenAsync();
        }

        public sealed class LoginPage : IPage
        {
            public string @default => "x";

            public Task OpenAsync() => Task.CompletedTask;

            public Task PrepareAsync() => Task.CompletedTask;
        }

        public sealed class SettingsPage
        {
            public Task OpenAsync() => Task.CompletedTask;
        }

        public sealed class NoInputModelAttribute(string reason) : Attribute
        {
            public string Reason { get; } = reason;
        }

        public sealed class SignInSteps
        {
            private readonly LoginPage page;

            public SignInSteps(LoginPage page)
            {
                this.page = page;
                _ = page.PrepareAsync();
            }

            public Task EnterAsync() => page.OpenAsync();
        }

        public static class PageExtensions
        {
            extension(SettingsPage page)
            {
                public Task CloseAsync() => Task.CompletedTask;
            }
        }

        public abstract class SuiteBase
        {
            [Before(Test)]
            public Task StartAsync() => Task.CompletedTask;

            protected Task SignInAsync() => Task.CompletedTask;
        }

        public sealed class SessionFixture : IAsyncInitializer
        {
            public string Value => "session";

            public Task InitializeAsync() => Task.CompletedTask;
        }

        public sealed class DataFixture
        {
            public string Value => "data";
        }

        public enum Kind
        {
            One,
            Two,
        }

        public sealed record Model(Kind Kind);
        """;

    private const string Tests = """
        using Sample.Pages;

        namespace Sample.Tests;

        [ClassDataSource<SessionFixture>(Shared = SharedType.PerTestSession)]
        public sealed class SampleTests(SessionFixture session) : SuiteBase
        {
            [ClassDataSource<DataFixture>(Shared = SharedType.PerTestSession)]
            public required DataFixture Data { get; init; }

            public static IEnumerable<Model> Models() => [new Model(Kind.One)];

            [Test]
            public async Task ThroughTheBase() { await SignInAsync(); }

            [Test]
            public async Task ThroughAStepClass() { await new SignInSteps(new LoginPage()).EnterAsync(); }

            [Test]
            public async Task ThroughAnInterface() { IPage page = new LoginPage(); await page.OpenAsync(); }

            [Test]
            [NoInputModel("It only opens and closes the settings.")]
            public async Task OnlyTheSettings() { var page = new SettingsPage(); await page.OpenAsync(); await page.CloseAsync(); }

            [Test]
            public async Task WithTheFixtures() { _ = session.Value; _ = Data.Value; }

            [Test]
            [MethodDataSource(nameof(Models))]
            public async Task WithAModel(Model model) { await Task.Yield(); }

            [Test]
            public async Task WithAnEscapedName() { _ = new LoginPage().@default; }

            [Test]
            public async Task WithAMissingName() { await Missing.OpenAsync(); }
        }
        """;

    private const string TestsPath = "src/Platform/UI.Admin.AutomationTests/src/Tests/Sample/SampleTests.cs";

    private const string RecordingsCheck = ".github/workflows/Platform.UI.Admin.Recordings-check.yml";

    private const string SharedStep = "AuthKitHostedPage.EnterCredentialsAsync";

    private const string SignInTest = "SignInTests.SignIn_SignedOutDeepLink_ReturnsToThePage";

    private static readonly Lazy<SourceGraph> Sample = new(
        () => SourceGraph.Build(new Dictionary<string, string>
        {
            ["src/Platform/UI.Admin.AutomationTests/src/Pages/Pages.cs"] = Pages,
            [TestsPath] = Tests,
        }),
        LazyThreadSafetyMode.ExecutionAndPublication);

    private static readonly Lazy<(string Repository, RecordingSelector Selector, SourceGraph Graph)?> Real = new(LoadReal, LazyThreadSafetyMode.ExecutionAndPublication);

    // Two pages with an OpenAsync each: a call binds to its page's, so the other page's change reaches no other test.
    [Test]
    public async Task TwoMembersOfOneName_AreTwoDeclarations()
    {
        var graph = Sample.Value;

        await Assert.That(Bound(graph.UsersOf("SettingsPage.OpenAsync"))).IsEquivalentTo(["SampleTests.OnlyTheSettings"]);
        await Assert.That(Bound(graph.UsersOf("LoginPage.OpenAsync"))).IsEquivalentTo(["SampleTests.ThroughAStepClass", "SampleTests.ThroughAnInterface"]);
    }

    // A step reached through the base class, a step class with its constructor, and an interface's implementation.
    [Test]
    public async Task AStep_IsReachedThroughTheBaseAStepClassAndAnInterface()
    {
        var graph = Sample.Value;

        await Assert.That(Bound(graph.UsersOf("SuiteBase.SignInAsync"))).IsEquivalentTo(["SampleTests.ThroughTheBase"]);
        await Assert.That(Bound(graph.UsersOf("SignInSteps.EnterAsync"))).IsEquivalentTo(["SampleTests.ThroughAStepClass"]);
        await Assert.That(Bound(graph.UsersOf("LoginPage.PrepareAsync"))).IsEquivalentTo(["SampleTests.ThroughAStepClass"]);
        await Assert.That(graph.UsersOf("IPage.OpenAsync")).Contains("SampleTests.ThroughAnInterface");
        await Assert.That(graph.UsersOf("LoginPage.OpenAsync")).Contains("IPage.OpenAsync");
        await Assert.That(Bound(graph.UsersOf("PageExtensions.CloseAsync"))).IsEquivalentTo(["SampleTests.OnlyTheSettings"]);
        await Assert.That(Bound(graph.UsersOf("LoginPage.default"))).IsEquivalentTo(["SampleTests.WithAnEscapedName"]);
    }

    // [NoInputModel("…")] changes nothing the test does, so a change of the attribute's class reaches no test.
    [Test]
    public async Task NoInputModel_ReachesNoTest()
    {
        await Assert.That(Sample.Value.UsersOf("NoInputModelAttribute")).IsEquivalentTo(["NoInputModelAttribute", "NoInputModelAttribute.Reason"]);
    }

    // A fixture on the class and the hook of a base class run for every test of the class, through its header; a
    // fixture read through a property for the test that reads it; a data source by its nameof, a model record and its
    // enum for the test that takes them.
    [Test]
    public async Task FixturesHooksAndModels_ReachTheirTests()
    {
        var graph = Sample.Value;
        var all = new[]
        {
            "SampleTests.OnlyTheSettings",
            "SampleTests.ThroughAStepClass",
            "SampleTests.ThroughAnInterface",
            "SampleTests.ThroughTheBase",
            "SampleTests.WithAMissingName",
            "SampleTests.WithAModel",
            "SampleTests.WithAnEscapedName",
            "SampleTests.WithTheFixtures",
        };

        await Assert.That(Tested(graph.UsersOf("SessionFixture.InitializeAsync"))).IsEquivalentTo(all);
        await Assert.That(Tested(graph.UsersOf("SuiteBase.StartAsync"))).IsEquivalentTo(all);
        await Assert.That(Tested(graph.UsersOf("DataFixture.Value"))).IsEquivalentTo(["SampleTests.WithTheFixtures"]);
        await Assert.That(Tested(graph.UsersOf("SessionFixture.Value"))).IsEquivalentTo(["SampleTests.WithTheFixtures"]);
        await Assert.That(Tested(graph.UsersOf("SampleTests.Models"))).IsEquivalentTo(["SampleTests.WithAModel"]);
        await Assert.That(Tested(graph.UsersOf("Kind"))).IsEquivalentTo(["SampleTests.WithAModel"]);
    }

    // A name that binds to nothing uses every declaration of its simple name, so a gap selects too much, and Unbound
    // shows it with its line.
    [Test]
    public async Task ANameThatDoesNotBind_UsesEveryDeclarationOfItsName()
    {
        var graph = Sample.Value;
        var line = Tests.Split('\n').ToList().FindIndex(text => text.Contains("WithAMissingName", StringComparison.Ordinal)) + 1;

        await Assert.That(graph.UsersOf("SettingsPage.OpenAsync")).Contains("SampleTests.WithAMissingName");
        await Assert.That(graph.UsersOf("LoginPage.OpenAsync")).Contains("SampleTests.WithAMissingName");
        await Assert.That(graph.Unbound).IsEquivalentTo([$"{TestsPath}:{line} Missing", $"{TestsPath}:{line} OpenAsync"]);
    }

    [Test]
    public async Task TheRealSources_BindEveryName()
    {
        var (_, _, graph) = RealOrSkip();

        await Assert.That(graph.Unbound).IsEmpty().Because(
            $"a name that binds to nothing makes the recording selector take every declaration of that name, so each is a gap in the source graph: fix the line, or, when the build gives the name through a global using (obj/*.GlobalUsings.g.cs), add that using to SourceGraph.GlobalUsings:{Environment.NewLine}  {string.Join($"{Environment.NewLine}  ", graph.Unbound)}");
    }

    [Test]
    public async Task EverySourceFolder_ExistsAndHasSources()
    {
        var (repository, selector, _) = RealOrSkip();
        var fileSystem = new FileSystem();
        var code = selector.Code();

        foreach (var folder in RecordingSelector.SourceFolders)
        {
            await Assert.That(fileSystem.Directory.Exists(fileSystem.Path.Combine(repository, folder))).IsTrue().Because($"RecordingSelector.SourceFolders names {folder}, which is not a folder of the repository.");
            await Assert.That(code.Keys.Any(path => path.StartsWith(folder + "/", StringComparison.Ordinal))).IsTrue().Because($"{folder} of RecordingSelector.SourceFolders has no .cs file the selector reads.");
        }
    }

    [Test]
    public async Task AStepOfAutomationShared_ReachesTheTestsThatSignIn()
    {
        var (_, _, graph) = RealOrSkip();

        await Assert.That(graph.UsersOf(SharedStep)).Contains(SignInTest).Because($"{SignInTest} signs in through {SharedStep} of Automation.Shared.");
    }

    // Every test reaches PlatformTest.CleanUpAsync, which the framework calls. It names nothing of the deletion of the
    // disposable targets, so a change of those API helpers selects the tests with a disposable target, not the suite.
    [Test]
    public async Task TheDeletionOfDisposableTargets_ReachesOnlyTheTestsThatCreateOne()
    {
        var (_, _, graph) = RealOrSkip();
        var users = graph.UsersOf("DisposableTargets.DeleteAndPurgeAsync");

        await Assert.That(users).Contains("PlatformTest.CreateDisposableProjectAsync");
        await Assert.That(users).DoesNotContain("PlatformTest.CleanUpAsync");
        await Assert.That(users).DoesNotContain(SignInTest);
    }

    // The workflow that checks the recordings of a pull request runs for every folder whose code the selector reads.
    [Test]
    public async Task TheRecordingsCheck_RunsForEverySourceFolder()
    {
        var (repository, _, _) = RealOrSkip();
        var fileSystem = new FileSystem();
        var workflow = fileSystem.File.ReadAllText(fileSystem.Path.Combine(repository, RecordingsCheck));

        foreach (var folder in RecordingSelector.SourceFolders)
        {
            await Assert.That(workflow).Contains($"- '{folder}/**'").Because($"{RecordingsCheck} runs on a pull request that changes the code the recording selector reads, so its paths list '{folder}/**' of RecordingSelector.SourceFolders.");
        }
    }

    // The tests among the users: the keys of SampleTests' test methods.
    private static IEnumerable<string> Tested(IEnumerable<string> users)
    {
        return users.Where(user => user.StartsWith("SampleTests.", StringComparison.Ordinal) && user != "SampleTests.Models" && user != "SampleTests.Data").Order(StringComparer.Ordinal);
    }

    // The tests among the users, without the one whose missing name reaches every declaration of its name.
    private static IEnumerable<string> Bound(IEnumerable<string> users)
    {
        return Tested(users).Where(user => user != "SampleTests.WithAMissingName");
    }

    private static (string Repository, RecordingSelector Selector, SourceGraph Graph) RealOrSkip()
    {
        if (Real.Value is not { } real)
        {
            Skip.Test("The test assembly runs outside the repository, so the sources are not at hand.");
            throw new InvalidOperationException("Unreachable.");
        }

        return real;
    }

    private static (string Repository, RecordingSelector Selector, SourceGraph Graph)? LoadReal()
    {
        var fileSystem = new FileSystem();
        if (NarrationTests.FindRepository(fileSystem) is not { } repository)
        {
            return null;
        }

        var selector = new RecordingSelector(fileSystem, repository, id => id);
        return (repository, selector, SourceGraph.Build(selector.Code()));
    }
}

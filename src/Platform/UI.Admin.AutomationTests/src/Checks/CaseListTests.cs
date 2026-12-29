using System.IO.Abstractions;
using _42.Testing.UI.Automation.Runtime.TUnit;

namespace _42.Platform.UI.Admin.AutomationTests.Checks;

// docs/Platform/UI.Admin.AutomationTests/test-cases.md names the test of every case with its variant, and every test
// without an input model with its reason (CaseListCheck). Plain TUnit tests, no target; the check of the list is skipped
// when the test assembly runs outside the repository.
[Category(PlatformCategories.Checks)]
[Unreported]
public sealed class CaseListTests
{
    private const string List = """
        # Test cases

        ## Section

        ### Samples (`SampleTests`)

        | Reference | Testiny | Title | Priority | Role | Mode | Test |
        |---|---|---|---|---|---|---|
        | SMP-TAB-01 | 8 | The tabs | High | Admin | B | `Sample_SwitchTabs(one-key)` |
        | SMP-TAB-04 | 11 | Old links | Low | Admin | B | `Sample_OpenOldLinks` |

        ## Tests without an input model

        | Reference | Testiny | Test | Reason |
        |---|---|---|---|
        | SMP-TAB-04 | 11 | `SampleTests.Sample_OpenOldLinks` | It only opens the old links. |
        """;

    private static readonly ListedCase Tabs = new("8", "SampleTests.Sample_SwitchTabs(one-key)");
    private static readonly ListedCase OldLinks = new("11", "SampleTests.Sample_OpenOldLinks", "It only opens the old links.");

    [Test]
    public async Task TheListOfTheCases_NamesTheirTestsAndReasons()
    {
        if (CaseListCheck.CheckRepository(new FileSystem(), typeof(CaseListTests).Assembly) is not { } problems)
        {
            Skip.Test("The test assembly runs outside the repository, so test-cases.md is not at hand.");
            throw new InvalidOperationException("Unreachable.");
        }

        await Assert.That(problems).IsEmpty().Because(
            $"{CaseListCheck.RelativePath} names the test of each case as the code has it, and lists each test with [NoInputModel] with its reason; correct the list:{Environment.NewLine}  {string.Join($"{Environment.NewLine}  ", problems)}");
    }

    // Without tests of cases the check above would find nothing to compare.
    [Test]
    public async Task TheTestsOfTheAssembly_HaveVariantsAndReasons()
    {
        var tests = CaseListCheck.TestsOf(typeof(CaseListTests).Assembly);

        await Assert.That(tests.Count(test => test.Test.EndsWith(')'))).IsGreaterThan(200);
        await Assert.That(tests.Count(test => test.Reason is not null)).IsGreaterThan(20);
    }

    [Test]
    public async Task AListLikeTheTests_HasNoProblem()
    {
        await Assert.That(CaseListCheck.Problems(List, [Tabs, OldLinks])).IsEmpty();
        await Assert.That(CaseListCheck.Problems(List.ReplaceLineEndings("\r\n"), [Tabs, OldLinks])).IsEmpty();
    }

    [Test]
    public async Task ARowOfAnotherVariant_OrATestWithoutARow_IsAProblem()
    {
        var problems = CaseListCheck.Problems(List, [Tabs with { Test = "SampleTests.Sample_SwitchTabs(two-keys)" }, OldLinks, new("9", "SampleTests.Sample_Open")]);

        await Assert.That(problems).IsEquivalentTo(
        [
            "case 8: SampleTests.Sample_SwitchTabs(two-keys) is not in the list of its section",
            "case 9: SampleTests.Sample_Open is not in the list of its section",
            "case 8: SampleTests.Sample_SwitchTabs(one-key) is in the list of its section, but the case has no such test",
        ]);
    }

    [Test]
    public async Task AnotherReason_IsAProblem()
    {
        var problems = CaseListCheck.Problems(List, [Tabs, OldLinks with { Reason = "It only looks." }]);

        await Assert.That(problems).IsEquivalentTo(
        [
            "case 11: SampleTests.Sample_OpenOldLinks: It only looks. has [NoInputModel], but is not in \"Tests without an input model\"",
            "case 11: SampleTests.Sample_OpenOldLinks: It only opens the old links. is in \"Tests without an input model\", but no [NoInputModel] says so",
        ]);
    }

    [Test]
    public async Task ATestThatGotAModel_AndOneThatHasNoneNow_AreProblems()
    {
        var problems = CaseListCheck.Problems(List, [Tabs with { Test = "SampleTests.Sample_SwitchTabs", Reason = "It only clicks." }, OldLinks with { Reason = null }]);

        await Assert.That(problems).IsEquivalentTo(
        [
            "case 8: SampleTests.Sample_SwitchTabs is not in the list of its section",
            "case 8: SampleTests.Sample_SwitchTabs(one-key) is in the list of its section, but the case has no such test",
            "case 8: SampleTests.Sample_SwitchTabs: It only clicks. has [NoInputModel], but is not in \"Tests without an input model\"",
            "case 11: SampleTests.Sample_OpenOldLinks: It only opens the old links. is in \"Tests without an input model\", but no [NoInputModel] says so",
        ]);
    }

    [Test]
    public async Task ARowWithoutATest_IsAProblem()
    {
        await Assert.That(CaseListCheck.Problems(List, [OldLinks])).IsEquivalentTo(
            ["case 8: SampleTests.Sample_SwitchTabs(one-key) is in the list of its section, but the case has no such test"]);
    }

    // What a merge leaves when it keeps both sides: the row twice, or the old one next to the new one.
    [Test]
    public async Task ASecondRowOfACase_IsAProblem()
    {
        const string Row = "| SMP-TAB-01 | 8 | The tabs | High | Admin | B | `Sample_SwitchTabs(one-key)` |";
        var twice = List.Replace(Row, $"{Row}\n{Row}", StringComparison.Ordinal);
        var stale = List.Replace(Row, $"{Row}\n{Row.Replace("one-key", "old-key", StringComparison.Ordinal)}", StringComparison.Ordinal);

        await Assert.That(CaseListCheck.Problems(twice, [Tabs, OldLinks])).IsEquivalentTo(
            ["case 8: SampleTests.Sample_SwitchTabs(one-key) is in the list 2 times"]);
        await Assert.That(CaseListCheck.Problems(stale, [Tabs, OldLinks])).IsEquivalentTo(
            ["case 8: SampleTests.Sample_SwitchTabs(old-key) is in the list of its section, but the case has no such test"]);
    }

    // A case that two tests link has a row for each.
    [Test]
    public async Task ACaseOfTwoTests_HasARowForEach()
    {
        var onThePhone = Tabs with { Test = "SampleTests.Sample_SwitchTabs(phone)" };

        await Assert.That(CaseListCheck.Problems(List, [Tabs, onThePhone, OldLinks])).IsEquivalentTo(
            ["case 8: SampleTests.Sample_SwitchTabs(phone) is not in the list of its section"]);
    }
}

using System.IO.Abstractions;
using _42.Platform.Exhibition.Apps.Shared.UnitTests.Stage;

namespace _42.Platform.Exhibition.Apps.Shared.UnitTests;

// The resolved documents of the stage at its baseline, committed as files: what the applications read from the
// platform, for their tests. A change of the data set or of the platform's merge and bindings shows here as a diff.
public class StageFixtureTests
{
    private const string OutputFolder = "Fixtures/stage/resolved";
    private const string SourceFolder = "src/Platform/Exhibition/Apps.Shared/test/Fixtures/stage/resolved";

    private readonly IFileSystem _fileSystem = new FileSystem();
    private readonly ExhibitStage _stage;

    public StageFixtureTests()
    {
        _stage = ExhibitStage.Load(_fileSystem);
    }

    // Every AppUsage, and the JobInstance that LooneyCAD shows.
    public static TheoryData<string> Keys =>
    [
        "exe.acme.cad.anvil-logistics",
        "exe.acme.crm.rocket-skates",
        "exe.acme.crm.tunnel-painting",
        "exe.acme.hr.anvil-logistics",
        "exe.acme.hr.rocket-skates",
        "exe.acme.hr.tunnel-painting",
        "exe.globex.crm.talent-acquisition",
        "exe.globex.hr.talent-acquisition",
        "exe.globex.social.doomsday-ux",
        "exe.globex.social.talent-acquisition",
        "uxe.acme.cad.anvil-logistics.gravity-suspension-worker",
    ];

    [Theory]
    [MemberData(nameof(Keys))]
    public async Task ResolvedDocument_AtTheBaseline_IsTheCommittedFixture(string key)
    {
        var resolved = await _stage.ResolveAsync(key, ExhibitStage.BaselineNow);

        var problem = FixtureFiles.Verify(_fileSystem, $"{OutputFolder}/{key}.resolved.json", $"{SourceFolder}/{key}.resolved.json", FixtureFiles.Format(resolved));

        problem.ShouldBeNull();
    }

    [Fact]
    public void Fixtures_CoverEveryAppUsageAndJobInstanceOfTheSet()
    {
        var keys = _stage.AnnotationKeys.Where(key => key.StartsWith("exe.", StringComparison.Ordinal) || key.StartsWith("uxe.", StringComparison.Ordinal));

        Keys.Select(row => row.Data).ShouldBe(keys, ignoreOrder: true);
    }
}

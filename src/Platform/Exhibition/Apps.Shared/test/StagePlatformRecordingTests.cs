using System.IO.Abstractions;
using _42.Platform.Exhibition.Apps.Shared.UnitTests.Stage;
using _42.Platform.Exhibition.Apps.Shared.UnitTests.Support;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace _42.Platform.Exhibition.Apps.Shared.UnitTests;

// The walk of the calculation is the one part of the platform's read that the stage writes again, so it is checked
// against the platform itself. Fixtures/platform/effective holds the effective documents (ancestors, templates and
// the own document merged, bindings not evaluated) that the exhibition in production answered on 2026-12-01 for the
// deepest node of Acme and an AppUsage of Globex, in its view default, which holds what the seed of this set wrote.
//
// The files are recordings, not computed: when the data set changes, read them again from a platform that is seeded
// with the changed set ('sform story config {key}', the Content), or remove a recording nobody can renew.
public class StagePlatformRecordingTests
{
    private readonly IFileSystem _fileSystem = new FileSystem();
    private readonly ExhibitStage _stage;

    public StagePlatformRecordingTests()
    {
        _stage = ExhibitStage.Load(_fileSystem);
    }

    [Theory]
    [InlineData("uxe.acme.cad.anvil-logistics.gravity-suspension-worker")]
    [InlineData("exe.globex.social.doomsday-ux")]
    public void EffectiveDocument_IsWhatThePlatformAnswered(string key)
    {
        var recorded = ReadRecording(key);

        var effective = _stage.GetEffectiveConfiguration(key);

        // by value: Cosmos DB stores a number, not its text, so the 99.0 of the set came back as 99
        JsonDifferences.Find(recorded, effective).ShouldBeEmpty();
    }

    // A merge appends the members it adds, so the same order of the members is the same order of the merged documents.
    [Theory]
    [InlineData("uxe.acme.cad.anvil-logistics.gravity-suspension-worker")]
    [InlineData("exe.globex.social.doomsday-ux")]
    public void EffectiveDocument_HasItsMembersInTheOrderOfThePlatform(string key)
    {
        var recorded = ReadRecording(key);

        var effective = _stage.GetEffectiveConfiguration(key);

        JsonDifferences.FindMemberOrder(recorded, effective).ShouldBeEmpty();
    }

    private JObject ReadRecording(string key)
    {
        var path = _fileSystem.Path.Combine(AppContext.BaseDirectory, "Fixtures", "platform", "effective", $"{key}.effective.json");
        using var reader = new JsonTextReader(new StringReader(_fileSystem.File.ReadAllText(path))) { DateParseHandling = DateParseHandling.None };
        return JObject.Load(reader);
    }
}

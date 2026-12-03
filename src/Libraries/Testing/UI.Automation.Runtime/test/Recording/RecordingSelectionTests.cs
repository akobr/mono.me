using System.IO.Abstractions.TestingHelpers;
using _42.Testing.UI.Automation.Runtime.Recording;
using _42.Testing.UI.Automation.Runtime.UnitTests.Fakes;

namespace _42.Testing.UI.Automation.Runtime.UnitTests.Recording;

public sealed class RecordingSelectionTests
{
    [Fact]
    public void Find_MatchesTheClassAndMethod_OnTheSessionsLayout()
    {
        var selection = new RecordingSelection(
            "origin/main",
            [
                new RecordingSelection.Entry("SampleTests.Bulk", ["2"], "Annotations", "sha256:aa"),
                new RecordingSelection.Entry("SampleTests.Sheet", ["112"], "Annotations", "sha256:bb", Phone: true),
            ]);

        selection.Find(TestData.Identity("Bulk"), phone: false).ShouldNotBeNull().SourceHash.ShouldBe("sha256:aa");
        selection.Find(TestData.Identity("Bulk"), phone: true).ShouldBeNull();
        selection.Find(TestData.Identity("Sheet"), phone: true).ShouldNotBeNull();
        selection.Find(TestData.Identity("Sheet"), phone: false).ShouldBeNull();
        selection.Find(TestData.Identity("Other"), phone: false).ShouldBeNull();
        RecordingSelection.NameOf(TestData.Identity("Bulk")).ShouldBe("SampleTests.Bulk");
    }

    [Fact]
    public void WriteAndRead_KeepTheSelection()
    {
        var files = new MockFileSystem();
        files.Directory.CreateDirectory("/run");
        var selection = new RecordingSelection(null, [new RecordingSelection.Entry("SampleTests.Bulk", ["2"], "Annotations", "sha256:aa", Reason: "test changed", Source: "src/Tests/SampleTests.cs", Line: 12)]);

        selection.Write(files, "/run/recording-selection.json");
        var read = RecordingSelection.Read(files, "/run/recording-selection.json");

        read.Base.ShouldBeNull();
        read.Tests.ShouldHaveSingleItem().ShouldBe(selection.Tests[0] with { Cases = read.Tests[0].Cases });
        read.Tests[0].Cases.ShouldBe(["2"]);
        files.File.ReadAllText("/run/recording-selection.json").ShouldContain("\"sourceHash\": \"sha256:aa\"");
    }
}

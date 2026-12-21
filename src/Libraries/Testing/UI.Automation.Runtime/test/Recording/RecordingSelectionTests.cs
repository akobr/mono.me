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

    // An entry of a variant selects that variant; an entry without one selects every variant of the method, as an older
    // file does.
    [Fact]
    public void Find_MatchesTheVariant_OrAnEntryWithoutOne()
    {
        var selection = new RecordingSelection(
            "origin/main",
            [
                new RecordingSelection.Entry("SampleTests.Restore", ["12"], "Schemas", "sha256:type", Variant: "type"),
                new RecordingSelection.Entry("SampleTests.Restore", ["13"], "Schemas", "sha256:annotation", Variant: "annotation"),
                new RecordingSelection.Entry("SampleTests.Bulk", ["2"], "Annotations", "sha256:bulk"),
            ]);

        selection.Find(Variant("Restore", "annotation"), phone: false).ShouldNotBeNull().SourceHash.ShouldBe("sha256:annotation");
        selection.Find(Variant("Restore", "type"), phone: false).ShouldNotBeNull().SourceHash.ShouldBe("sha256:type");
        selection.Find(Variant("Restore", "descendant"), phone: false).ShouldBeNull();
        selection.Find(TestData.Identity("Restore"), phone: false).ShouldBeNull();
        selection.Find(Variant("Bulk", "large"), phone: false).ShouldNotBeNull().SourceHash.ShouldBe("sha256:bulk");
        selection.Find(TestData.Identity("Bulk"), phone: false).ShouldNotBeNull().SourceHash.ShouldBe("sha256:bulk");
    }

    [Fact]
    public void WriteAndRead_KeepTheSelection()
    {
        var files = new MockFileSystem();
        files.Directory.CreateDirectory("/run");
        var selection = new RecordingSelection(
            "origin/main",
            [
                new RecordingSelection.Entry("SampleTests.Bulk", ["2"], "Annotations", "sha256:aa", Reason: "test changed", Source: "src/Tests/SampleTests.cs", Line: 12),
                new RecordingSelection.Entry("SampleTests.Restore", ["12"], "Schemas", "sha256:bb", Reason: "uses App.WaitForReadyAsync", Source: "src/Tests/SampleTests.cs", Line: 21, Variant: "type", Shared: true),
            ],
            ["PlatformTargetCheck.RunAsync"]);

        selection.Write(files, "/run/recording-selection.json");
        var read = RecordingSelection.Read(files, "/run/recording-selection.json");
        var text = files.File.ReadAllText("/run/recording-selection.json");

        read.Base.ShouldBe("origin/main");
        read.Tests.Count.ShouldBe(2);
        read.Tests[0].ShouldBe(selection.Tests[0] with { Cases = read.Tests[0].Cases });
        read.Tests[1].ShouldBe(selection.Tests[1] with { Cases = read.Tests[1].Cases });
        read.Tests[0].Cases.ShouldBe(["2"]);
        read.Unused.ShouldBe(["PlatformTargetCheck.RunAsync"]);
        text.ShouldContain("\"sourceHash\": \"sha256:aa\"");
        text.ShouldContain("\"variant\": \"type\"");
        text.ShouldContain("\"shared\": true");
        text.ShouldContain("\"variant\": null");
    }

    // A file of an older selector has no variant, shared or unused.
    [Fact]
    public void Read_AFileWithoutTheNewMembers_ReadsAsBefore()
    {
        var files = new MockFileSystem();
        files.AddFile("/run/recording-selection.json", new MockFileData("""
            {
              "base": null,
              "tests": [
                { "test": "SampleTests.Bulk", "cases": ["2"], "area": "Annotations", "sourceHash": "sha256:aa", "phone": false, "reason": "all", "source": "src/Tests/SampleTests.cs", "line": 12 }
              ]
            }
            """));

        var read = RecordingSelection.Read(files, "/run/recording-selection.json");

        read.Unused.ShouldBeNull();
        var entry = read.Tests.ShouldHaveSingleItem();
        entry.Variant.ShouldBeNull();
        entry.Shared.ShouldBeFalse();
        read.Find(Variant("Bulk", "large"), phone: false).ShouldBe(entry);
    }

    private static TestIdentity Variant(string method, string variant)
    {
        return TestData.Identity(method) with { DisplayName = $"{method}({variant})", Variant = variant };
    }
}

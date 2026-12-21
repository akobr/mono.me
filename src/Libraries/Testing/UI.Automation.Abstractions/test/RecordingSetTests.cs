namespace _42.Testing.UI.Automation.Abstractions.UnitTests;

public sealed class RecordingSetTests
{
    [Fact]
    public void RecordingSetFiles_AreInTheOrderOfWriting_TheVideoLast()
    {
        RecordingSetFiles.All.Select(kind => kind.Suffix).ShouldBe([".vtt", ".chapters.vtt", ".srt", ".timeline.json", ".input.json", ".output.json", ".cast", ".log", ".review.json", ".webm"]);
        RecordingSetFiles.All[^1].ShouldBeSameAs(RecordingSetFiles.Video);
        RecordingSetFiles.ForArtifact("timeline.json").ShouldBeSameAs(RecordingSetFiles.Timeline);
        RecordingSetFiles.ForArtifact("console.log").ShouldBeNull();
        RecordingSetFiles.ForSuffix(".chapters.vtt").ShouldBeSameAs(RecordingSetFiles.Chapters);
        RecordingSetFiles.ForSuffix(".json").ShouldBeNull();
    }

    [Fact]
    public void Group_MakesTheSetsOfTheCase_NewestFirst_WithTheirFilesInOrder()
    {
        RecordingSetFile[] files =
        [
            File("case-SCH-TYP-06-20261219-bbbbbbb.webm"),
            File("case-SCH-TYP-06-20261219-bbbbbbb.timeline.json"),
            File("case-SCH-TYP-06-20261218-aaaaaaa.timeline.json"),
            File("case-SCH-TYP-06-20261219-ccccccc.timeline.json"),
            File("case-SCH-TYP-06-20261219-bbbbbbb.vtt"),
            File("case-SCH-TYP-06-20261220-ddddddd.timeline.json"),
            File("case-SCH-TYP-06-A-20261221-eeeeeee.webm"),
            File("case-sch-typ-06-20261217-fffffff.webm"),
            File("notes.md"),
        ];

        var sets = RecordingSet.Group("Repository", " SCH-TYP-06 ", files);

        sets.Select(set => set.BaseName).ShouldBe(
        [
            "case-SCH-TYP-06-20261220-ddddddd",
            "case-SCH-TYP-06-20261219-bbbbbbb",
            "case-SCH-TYP-06-20261219-ccccccc",
            "case-SCH-TYP-06-20261218-aaaaaaa",
            "case-sch-typ-06-20261217-fffffff",
        ]);
        var newestComplete = sets.First(set => set.Complete);
        newestComplete.BaseName.ShouldBe("case-SCH-TYP-06-20261219-bbbbbbb");
        newestComplete.System.ShouldBe("Repository");
        newestComplete.Date.ShouldBe(new DateOnly(2026, 12, 19));
        newestComplete.Commit.ShouldBe("bbbbbbb");
        newestComplete.Files.Select(file => file.Suffix).ShouldBe([".vtt", ".timeline.json", ".webm"]);
        newestComplete.Find(RecordingSetFiles.Timeline).ShouldNotBeNull().Locator.ShouldBe("locator:case-SCH-TYP-06-20261219-bbbbbbb.timeline.json");
        newestComplete.Find(RecordingSetFiles.Review).ShouldBeNull();
        sets[0].Complete.ShouldBeFalse();
    }

    [Fact]
    public void Group_GivesTheVariantsOfOneCaseDayAndCommit_ASetEach()
    {
        var sets = RecordingSet.Group(
            "Testiny",
            "491",
            [
                File("case-491-20261219-3a6b6db-type.webm"),
                File("case-491-20261219-3a6b6db-two_words.webm"),
                File("case-491-20261219-3a6b6db-type.timeline.json"),
                File("case-491-20261219-3a6b6db.webm"),
            ]);

        sets.Select(set => (set.BaseName, set.Variant, set.Files.Count)).ShouldBe(
        [
            ("case-491-20261219-3a6b6db-type", "type", 2),
            ("case-491-20261219-3a6b6db-two_words", "two-words", 1),
            ("case-491-20261219-3a6b6db", null, 1),
        ]);
        sets.ShouldAllBe(set => set.Complete && set.CaseId == "491" && set.Commit == "3a6b6db");
    }

    [Fact]
    public void RecordingSetFile_FromName_ReadsTheSuffix_AndRefusesANameNotOfASet()
    {
        RecordingSetFile.FromName("case-491-20261219-3a6b6db.chapters.vtt", 12, "blob-1").ShouldBe(new RecordingSetFile("case-491-20261219-3a6b6db.chapters.vtt", ".chapters.vtt", 12, "blob-1"));
        RecordingSetFile.FromName("case-491-20261219-3a6b6db", 12, "blob-1").ShouldBeNull();
        RecordingSetFile.FromName("recording.webm", 12, "blob-1").ShouldBeNull();
    }

    private static RecordingSetFile File(string name)
    {
        return new RecordingSetFile(name, string.Empty, 1, $"locator:{name}");
    }
}

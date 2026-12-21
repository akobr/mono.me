namespace _42.Testing.UI.Automation.Abstractions.UnitTests;

public sealed class RecordingSetNameTests
{
    private static readonly DateTimeOffset RecordedAt = new(2026, 12, 19, 23, 30, 0, TimeSpan.FromHours(1));

    [Theory]
    [InlineData("491", "3a6b6db6fa59593bbec879394eb853051bc2180f", "case-491-20261219-3a6b6db")]
    [InlineData(" SCH-TYP-06 ", "3a6b6db", "case-SCH-TYP-06-20261219-3a6b6db")]
    [InlineData("ACC_06", " local ", "case-ACC_06-20261219-local")]
    public void Create_IsTheCaseTheDayAndTheShortCommit(string caseId, string commit, string expected)
    {
        RecordingSetName.Create(caseId, RecordedAt, commit).ShouldBe(expected);
    }

    [Theory]
    [InlineData("SCH TYP 06", "3a6b6db")]
    [InlineData("SCH/TYP", "3a6b6db")]
    [InlineData("-SCH", "3a6b6db")]
    [InlineData("SCH-", "3a6b6db")]
    [InlineData("..", "3a6b6db")]
    [InlineData("", "3a6b6db")]
    [InlineData("491", "")]
    [InlineData("491", "feat/x")]
    [InlineData("491", "3a.6b6db")]
    public void Create_RefusesAnIdOrACommitThatANameCannotHold(string caseId, string commit)
    {
        Should.Throw<ArgumentException>(() => RecordingSetName.Create(caseId, RecordedAt, commit));
    }

    [Fact]
    public void TryParse_ReadsANumericId()
    {
        RecordingSetName.TryParse("case-491-20261219-3a6b6db.webm", out var name).ShouldBeTrue();

        name.ShouldBe(new RecordingSetName("491", new DateOnly(2026, 12, 19), "3a6b6db", ".webm"));
        name.BaseName.ShouldBe("case-491-20261219-3a6b6db");
        name.FileName.ShouldBe("case-491-20261219-3a6b6db.webm");
    }

    [Theory]
    [InlineData("case-SCH-TYP-06-20261219-3a6b6db.timeline.json", "SCH-TYP-06", ".timeline.json")]
    [InlineData("case-SCH-TYP-06-20261219-3a6b6db.chapters.vtt", "SCH-TYP-06", ".chapters.vtt")]
    [InlineData("case-X-20261218-abc-20261219-3a6b6db.webm", "X-20261218-abc", ".webm")]
    [InlineData("case-1.2-20261219-3a6b6db.srt", "1.2", ".srt")]
    [InlineData("case-SCH-TYP-06-20261219-3a6b6db", "SCH-TYP-06", "")]
    public void TryParse_ReadsFromTheEnd_SoAnIdMayContainDashes(string fileName, string caseId, string suffix)
    {
        RecordingSetName.TryParse(fileName, out var name).ShouldBeTrue();

        name.CaseId.ShouldBe(caseId);
        name.Date.ShouldBe(new DateOnly(2026, 12, 19));
        name.Commit.ShouldBe("3a6b6db");
        name.Suffix.ShouldBe(suffix);
        name.FileName.ShouldBe(fileName);
    }

    [Theory]
    [InlineData("case-491-3a6b6db.webm")]
    [InlineData("case-491-20261219.webm")]
    [InlineData("case-491.webm")]
    [InlineData("case-491-20261340-3a6b6db.webm")]
    [InlineData("case-491-20261219-3a6b6db0.webm")]
    [InlineData("case--20261219-3a6b6db.webm")]
    [InlineData("recording-491-20261219-3a6b6db.webm")]
    [InlineData("case-491-20261219-3a6b6db.webm.")]
    [InlineData("")]
    [InlineData(null)]
    public void TryParse_RefusesANameWithoutADayOrACommit_OrNotOfASet(string? fileName)
    {
        RecordingSetName.TryParse(fileName, out var name).ShouldBeFalse();
        name.ShouldBeNull();
    }

    [Theory]
    [InlineData("491", "type", "case-491-20261219-3a6b6db-type")]
    [InlineData("SCH-TYP-06", "two-words", "case-SCH-TYP-06-20261219-3a6b6db-two_words")]
    [InlineData("X-20261218-abc", "20261217", "case-X-20261218-abc-20261219-3a6b6db-20261217")]
    [InlineData("12-20261218", "abcdefg", "case-12-20261218-20261219-3a6b6db-abcdefg")]
    [InlineData("491", "a-1-b", "case-491-20261219-3a6b6db-a_1_b")]
    public void ANameWithAVariant_EndsWithIt_AndParsesBack(string caseId, string variant, string expected)
    {
        var baseName = RecordingSetName.Create(caseId, RecordedAt, "3a6b6db6fa59593bbec879394eb853051bc2180f", variant);

        baseName.ShouldBe(expected);
        RecordingSetName.TryParse(baseName, out var name).ShouldBeTrue();
        name.ShouldBe(new RecordingSetName(caseId, new DateOnly(2026, 12, 19), "3a6b6db", string.Empty, variant));
        RecordingSetName.TryParse(baseName + RecordingSetFiles.Timeline.Suffix, out var file).ShouldBeTrue();
        file.ShouldBe(name with { Suffix = ".timeline.json" });
        file.FileName.ShouldBe(baseName + ".timeline.json");
    }

    // A short commit that looks like a day has 7 digits, one less than a day, and a variant may look like a commit.
    [Theory]
    [InlineData("case-491-20261219-2026121", "491", "2026121", null)]
    [InlineData("case-491-20261219-2026121-3a6b6db", "491", "2026121", "3a6b6db")]
    [InlineData("case-491-20261218-abc-20261219-3a6b6db", "491-20261218-abc", "3a6b6db", null)]
    [InlineData("case-491-20261219-local", "491", "local", null)]
    [InlineData("case-491-20261219-local-type", "491", "local", "type")]
    public void TryParse_ReadsANameInOneWayOnly(string baseName, string caseId, string commit, string? variant)
    {
        RecordingSetName.TryParse(baseName, out var name).ShouldBeTrue();

        name.ShouldBe(new RecordingSetName(caseId, new DateOnly(2026, 12, 19), commit, string.Empty, variant));
        name.BaseName.ShouldBe(baseName);
    }

    [Theory]
    [InlineData("")]
    [InlineData("two_words")]
    [InlineData("two words")]
    [InlineData("-type")]
    [InlineData("type-")]
    [InlineData("a--b")]
    [InlineData("type.v1")]
    public void Create_RefusesAVariantThatANameCannotHold(string variant)
    {
        Should.Throw<ArgumentException>(() => RecordingSetName.Create("491", RecordedAt, "3a6b6db", variant))
            .Message.ShouldStartWith($"'{variant}' cannot name a recording set: the name of a variant is letters and digits in words joined by '-'.");
    }

    [Fact]
    public void ANameThatCreateMade_ParsesBack()
    {
        var baseName = RecordingSetName.Create("SCH-TYP-06", RecordedAt, "3a6b6db6fa59593bbec879394eb853051bc2180f");

        RecordingSetName.TryParse(baseName + RecordingSetFiles.Review.Suffix, out var name).ShouldBeTrue();

        name.ShouldBe(new RecordingSetName("SCH-TYP-06", new DateOnly(2026, 12, 19), "3a6b6db", ".review.json"));
        RecordingSetName.CasePrefix("SCH-TYP-06").ShouldBe("case-SCH-TYP-06-");
        RecordingSetName.ShortCommit(" 3a6b6db6fa ").ShouldBe("3a6b6db");
    }
}

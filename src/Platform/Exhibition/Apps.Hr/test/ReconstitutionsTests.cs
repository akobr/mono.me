namespace _42.Platform.Exhibition.Apps.Hr.UnitTests;

// The method of a reconstitution and its text in the file.
public class ReconstitutionsTests
{
    private static readonly string[] Methods = ["accordion-shake", "inflate-with-bicycle-pump", "peel-off-the-pavement"];

    [Theory]
    [InlineData(0, "accordion-shake")]
    [InlineData(1, "inflate-with-bicycle-pump")]
    [InlineData(2, "peel-off-the-pavement")]
    [InlineData(3, "accordion-shake")]
    [InlineData(7, "inflate-with-bicycle-pump")]
    public void TheMethods_TakeTurnsByTheCount(int reconstitutionsBefore, string method)
    {
        Reconstitutions.Pick(Methods, reconstitutionsBefore).ShouldBe(method);
    }

    [Fact]
    public void WithoutAMethod_ThereIsNone()
    {
        Reconstitutions.Pick([], 2).ShouldBeNull();
        Reconstitutions.Pick(null, 2).ShouldBeNull();
        Reconstitutions.Pick(["peel-off-the-pavement"], 5).ShouldBe("peel-off-the-pavement");
    }

    // The four methods that the schema of ToonDayHR allows have a text each; anything else has a text too.
    [Fact]
    public void EveryMethod_HasItsText()
    {
        string?[] methods = [.. Methods, "reassemble-from-ashes", "a-method-of-next-season", null];

        var texts = methods.Select(Reconstitutions.Describe).ToList();

        texts.ShouldAllBe(text => !string.IsNullOrWhiteSpace(text) && text.EndsWith('.'));
        texts.ShouldBeUnique();
        Reconstitutions.Describe("reassemble-from-ashes").ShouldBe("Swept up and reassembled. The eyebrows will follow.");
        Reconstitutions.Describe("a-method-of-next-season").ShouldBe("Put back together by a method that the manual does not cover yet.");
        Reconstitutions.Describe(null).ShouldBe("Dusted off and sent back to work. Nobody wrote down how.");
        Reconstitutions.Describe("Accordion-Shake").ShouldBe(Reconstitutions.Describe("a-method-of-next-season"));
    }
}

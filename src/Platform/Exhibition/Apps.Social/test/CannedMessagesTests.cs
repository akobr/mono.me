using System.Text.RegularExpressions;

namespace _42.Platform.Exhibition.Apps.Social.UnitTests;

// The five messages that a visitor can post, and the filter that works on one of them.
public partial class CannedMessagesTests
{
    [Fact]
    public void TheMessages_AreFive_EachWithItsOwnId()
    {
        CannedMessages.All.Select(message => message.Id).ShouldBe(["cookies", "hammock", "cupholders", "submarine", "monologue"]);
        CannedMessages.All.ShouldAllBe(message => Id().IsMatch(message.Id));
        CannedMessages.All.Select(message => message.Text).Distinct().Count().ShouldBe(5);
    }

    // The SPA shows the texts as text, and the limit of the data set takes them all. Plain ASCII, so the length of a
    // text is the same number for everybody who counts it.
    [Fact]
    public void TheTexts_ArePlain_AndFitTheWorkspaceOfTheDataSet()
    {
        CannedMessages.All.ShouldAllBe(message => message.Text.Length <= 4000 && message.Text.All(character => character >= ' ' && character <= '~'));
        CannedMessages.All.Select(message => message.Text.Length).ShouldBe([78, 78, 80, 53, 362]);
    }

    [Fact]
    public void ExactlyOneMessage_IsRude()
    {
        var rude = CannedMessages.All.Where(message => ProfanityFilter.Apply(message.Text) != message.Text).ToList();

        rude.Select(message => message.Id).ShouldBe(["submarine"]);
        ProfanityFilter.Apply(rude[0].Text).ShouldBe("Which ********** parked a submarine in my spot again?");
    }

    [Theory]
    [InlineData("cookies", true)]
    [InlineData("monologue", true)]
    [InlineData("Cookies", false)]
    [InlineData("cookies ", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    [InlineData("nincompoop", false)]
    public void AMessage_IsFoundByItsExactId(string? id, bool found)
    {
        (CannedMessages.Find(id) is not null).ShouldBe(found);
    }

    [Theory]
    [InlineData("You nincompoop!", "You **********!")]
    [InlineData("NINCOMPOOP. Nincompoop? nincompoop", "**********. **********? **********")]
    [InlineData("A perfectly friendly ultimatum.", "A perfectly friendly ultimatum.")]
    [InlineData("", "")]
    public void TheFilter_MasksEveryLetterOfARudeWord_AndKeepsTheLength(string text, string expected)
    {
        var masked = ProfanityFilter.Apply(text);

        masked.ShouldBe(expected);
        masked.Length.ShouldBe(text.Length);
    }

    // The same rule as the names of the actions: a visitor's choice travels as a short lower-case id.
    [GeneratedRegex(@"^[a-z][a-z0-9]*(-[a-z0-9]+)*\z", RegexOptions.CultureInvariant)]
    private static partial Regex Id();
}

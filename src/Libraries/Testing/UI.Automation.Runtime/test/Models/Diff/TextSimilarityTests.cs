using _42.Testing.UI.Automation.Runtime.Models.Diff;

namespace _42.Testing.UI.Automation.Runtime.UnitTests.Models.Diff;

// The words of a text where .NET and JavaScript differ by themselves: the report and the recording player must split a
// text the same way, or a step pairs in one of them only.
public sealed class TextSimilarityTests
{
    [Theory]
    [InlineData("Click \"New\" in <rst>", "click|\"|new|\"|in|<rst>")]
    [InlineData("a_b 3.4 <two words>", "a_b|3|.|4|<|two|words|>")]
    [InlineData("\U0001F600\U0001F600 \U0001D4B3y", "\U0001F600|\U0001F600|\U0001D4B3y")]
    [InlineData("a\ufeffb\u00a0c\u0085d", "a|b|c|\u0085|d")]
    [InlineData("\u0130x", "i|\u0307|x")]
    [InlineData("\u039f\u03a3 \u03bf\u03c2 \u03a3", "\u03bf\u03c3|\u03bf\u03c3|\u03c3")]
    [InlineData(" ", "")]
    public void WordsOf_SplitsAsJavaScriptDoes(string text, string expected)
    {
        string.Join('|', TextSimilarity.WordsOf(text)).ShouldBe(expected);
    }

    // The signs of a line are the same in every line of its role, so they say nothing about which line it was.
    [Theory]
    [InlineData("- button \"Save\"", "- button \"Delete\"", false)]
    [InlineData("- button \"Save the key\"", "- button \"Save the value\"", true)]
    [InlineData("- }", "- }", true)]
    [InlineData("- }", "- ]", false)]
    [InlineData("", "", true)]
    public void IsAlike_CountsOnlyWordsOfLettersAndNumbers(string left, string right, bool expected)
    {
        TextSimilarity.IsAlike(left, right, 0.6).ShouldBe(expected);
        TextSimilarity.IsAlike(right, left, 0.6).ShouldBe(expected);
    }

    [Theory]
    [InlineData("row \"3 keys of rst.common\"", "row \"4 keys of rst.common\"", "3", "4")]
    [InlineData("Restored v1 of a schema", "Restored v2 of the schema", "v1 a", "v2 the")]
    [InlineData("a  b", "a b", "  ", " ")]
    [InlineData("the same", "the same", "", "")]
    [InlineData("- button \"Save\"\n- button \"Cancel\"", "- button \"Save\" [off]\n- button \"Cancel\" [off]", "", " [off]")]
    public void ReplacedWords_AreWhatTheOtherTextHasInTheirPlace(string left, string right, string older, string newer)
    {
        TextSimilarity.ReplacedWords(left, right).ShouldBe((older, newer));
    }
}

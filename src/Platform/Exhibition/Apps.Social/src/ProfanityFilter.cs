namespace _42.Platform.Exhibition.Apps.Social;

// The profanity filter of ScorpioSlack: every letter of a rude word becomes an asterisk, so the text keeps its
// length. The list is as rude as a cartoon gets.
internal static class ProfanityFilter
{
    private const char Mask = '*';

    private static readonly string[] RudeWords = ["nincompoop"];

    public static string Apply(string text)
    {
        foreach (var word in RudeWords)
        {
            text = text.Replace(word, new string(Mask, word.Length), StringComparison.OrdinalIgnoreCase);
        }

        return text;
    }

    // Whether the filter has work to do on the text.
    public static bool IsRude(string text)
    {
        return RudeWords.Any(word => text.Contains(word, StringComparison.OrdinalIgnoreCase));
    }
}

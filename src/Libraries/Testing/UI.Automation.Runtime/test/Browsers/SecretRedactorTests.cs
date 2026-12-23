using System.Text.Json;
using System.Text.RegularExpressions;
using _42.Testing.UI.Automation.Runtime.Browsers;

namespace _42.Testing.UI.Automation.Runtime.UnitTests.Browsers;

public class SecretRedactorTests
{
    private const string Key = "2s.YWNtZTpiaWxsaW5n.Q7x9Lm2Vn4Rt8Zp1_-Kd3Fh6";

    [Theory]
    [InlineData("found " + Key + ".", "found ***.")]
    [InlineData("found \"ZTpiaWxsaW5n.Q7x9Lm2Vn4Rt…\"", "found \"***…\"")]
    [InlineData("Q7x9Lm2Vn4Rt", "***")]
    [InlineData("Q7x9Lm2Vn4R", "Q7x9Lm2Vn4R")]
    [InlineData("Lm2Vn4Rt8Zp1_-K, then 2s.YWNtZTpiaW, then Kd3Fh6", "***, then ***, then Kd3Fh6")]
    [InlineData("YWNtZTpiaWxsaW5n YWNtZTpiaWxsaW5n", "*** ***")]
    [InlineData("nothing of it", "nothing of it")]
    [InlineData("", "")]
    public void RedactParts_ReplacesEachPart_OfTwelveCharactersOrMore(string text, string expected)
    {
        new SecretRedactor(Key).RedactParts(text).ShouldBe(expected);
    }

    // A value with a quote or a backslash that YAML has to quote (it begins with @), as Playwright writes it into an ARIA
    // snapshot, and in the call log of a fill.
    [Theory]
    [InlineData("- textbox \"Password\": \"@made\\\"up\\\\pool-0123456789\"", "- textbox \"Password\": \"***\"")]
    [InlineData("fill(\"@made\\\"up\\\\pool-0123456789\")", "fill(\"***\")")]
    [InlineData("- textbox \"Password\": @made\"up\\pool-0123456789", "- textbox \"Password\": ***")]
    public void Redact_HidesASecret_AsPlaywrightQuotesIt(string text, string expected)
    {
        new SecretRedactor("@made\"up\\pool-0123456789").Redact(text).ShouldBe(expected);
    }

    // A page shows one space for each run of white space, and a snapshot whose YAML quotes a key writes each ' twice.
    [Theory]
    [InlineData("- text: made up\\pool's 0123456789", "- text: ***")]
    [InlineData("- 'button \"made up\\\\pool''s 0123456789: #1\"'", "- 'button \"***: #1\"'")]
    [InlineData("fill(\"made\\n\\t up\\\\pool's 0123456789\")", "fill(\"***\")")]
    public void Redact_HidesASecretOfSeveralLines_AsAPageAndItsSnapshotShowIt(string text, string expected)
    {
        new SecretRedactor("made\n\t up\\pool's 0123456789").Redact(text).ShouldBe(expected);
    }

    // What the screenshot at the end covers. The same expression runs in the browser: nothing in it means something else in
    // JavaScript, or ends the selector that holds it.
    [Fact]
    public void TextPattern_FindsEachSecretInEachForm_AndHasNothingThatASelectorReads()
    {
        const string secret = "a/b.c*\"d' >>\n\\é+0123456789";
        var pattern = new SecretRedactor(secret, "second.secret", "ab").TextPattern.ShouldNotBeNull();

        pattern.Options.ShouldBe(RegexOptions.IgnoreCase);
        pattern.ToString().ShouldMatch(@"\A(?:[A-Za-z0-9|]|\\u[0-9A-F]{4}|\\s\+)+\z");
        pattern.Replace($"[{secret}] [{secret.Replace("\n", "\r\n   ", StringComparison.Ordinal)}] [{JsonEncodedText.Encode(secret)}] [{Uri.EscapeDataString(secret).ToLowerInvariant()}] second.secret secondxsecret ab", "***").ShouldBe("[***] [***] [***] [***] *** secondxsecret ab");
        new SecretRedactor("ab", null).TextPattern.ShouldBeNull();
    }

    // The raw form of the secret ends at the quote where the escaped one goes on: the longer match counts.
    [Fact]
    public void RedactParts_LeavesNothingOfAnEscapedSecret()
    {
        const string secret = "correct horse \"battery\" staple";
        var escaped = JsonEncodedText.Encode(secret).ToString();

        new SecretRedactor(secret).RedactParts($"[{escaped[2..^2]}]").ShouldBe("[***]");
    }

    // A block of a secret that repeats itself matches at many places.
    [Theory]
    [InlineData("aaaaaaaaaaaaaaaaaaaa")]
    [InlineData("abcabcabcabcabcabcabc")]
    public void RedactParts_TakesASecretThatRepeatsItself(string secret)
    {
        new SecretRedactor(secret).RedactParts($"x{secret[..15]}y{secret[1..14]}z").ShouldBe("x***y***z");
    }

    // Every part of every length from every place, between other text.
    [Fact]
    public void RedactParts_FindsEveryPart()
    {
        var redactor = new SecretRedactor(Key);
        for (var start = 0; start < Key.Length; start++)
        {
            for (var length = SecretRedactor.MinimumPartLength; start + length <= Key.Length; length++)
            {
                redactor.RedactParts($"<{Key.Substring(start, length)}>").ShouldBe("<***>");
            }
        }
    }

    [Fact]
    public void RedactParts_KeepsATextThatOnlySharesShortParts_WithASecretOfFewCharacters()
    {
        new SecretRedactor("pass-word-1", "ab").RedactParts("pass-word- and ab").ShouldBe("pass-word- and ab");
    }
}

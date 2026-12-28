using _42.Platform.Storyteller.Accessing;

namespace _42.Platform.Storyteller.Backend.Core.UnitTests;

public class WriteConsentRulesTests
{
    [Fact]
    public void NewCode_IsThreeGroupsOfThreeDigits()
    {
        for (var i = 0; i < 50; i++)
        {
            var code = WriteConsentRules.NewCode();

            code.ShouldMatch("^[0-9]{3}-[0-9]{3}-[0-9]{3}$");
            WriteConsentRules.NormalizeCode(code).ShouldBe(code);
        }
    }

    [Theory]
    [InlineData("482-915-037")]
    [InlineData("482915037")]
    [InlineData(" 482 915 037 ")]
    [InlineData("4829-150-37")]
    public void NormalizeCode_TakesWhatAPersonTypes(string typed)
    {
        WriteConsentRules.NormalizeCode(typed).ShouldBe("482-915-037");
    }

    // XXXX-XXXX is the code of a device sign-in, which gives full access: it never passes as the code of a consent.
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("482-915-03")]
    [InlineData("482-915-0370")]
    [InlineData("482-915-03x")]
    [InlineData("KDRT-WXPB")]
    [InlineData("٤٨٢-٩١٥-٠٣٧")]
    public void NormalizeCode_RefusesEverythingElse(string? typed)
    {
        WriteConsentRules.NormalizeCode(typed).ShouldBeNull();
    }

    [Fact]
    public void NormalizeCode_RefusesALongText()
    {
        WriteConsentRules.NormalizeCode("482-915-037" + new string(' ', 100)).ShouldBeNull();
    }
}

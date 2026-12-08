using System.Buffers.Text;
using System.Text;
using _42.Platform.Storyteller.ChangeEvents;

namespace _42.Platform.Storyteller.Backend.Core.UnitTests.ChangeEvents;

// The resume token of the watch (spec 424-49, section 7): base64url of "v1|{organization}|{project}|{view}|{sequence}",
// opaque to clients; anything else does not parse.
public class ChangeEventResumeTokenTests
{
    [Fact]
    public void Format_IsBase64UrlOfTheVersionTheViewAndTheSequence()
    {
        var token = ChangeEventResumeToken.Create("northwind", "crm", "default", 42).Format();

        Encoding.UTF8.GetString(Base64Url.DecodeFromChars(token)).ShouldBe("v1|northwind|crm|default|42");
        token.ShouldNotContain('=');
        token.ShouldNotContain('+');
        token.ShouldNotContain('/');
    }

    [Theory]
    [InlineData("northwind", "crm", "default", 0L)]
    [InlineData("northwind", "crm", "default", 1L)]
    [InlineData("acme-corp", "web.app", "feature_1", long.MaxValue)]
    [InlineData("a|b", "c%d", "e f", 7L)]
    public void Format_ParsesBackToTheSameToken(string organization, string project, string view, long sequence)
    {
        var token = ChangeEventResumeToken.Create(organization, project, view, sequence);

        ChangeEventResumeToken.TryParse(token.Format(), out var parsed).ShouldBeTrue();

        parsed.ShouldBe(token);
    }

    [Fact]
    public void Format_EscapesTheSeparatorInNames()
    {
        var token = ChangeEventResumeToken.Create("a|b", "crm", "default", 3).Format();

        Encoding.UTF8.GetString(Base64Url.DecodeFromChars(token)).ShouldBe("v1|a%7Cb|crm|default|3");
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("not a token")]
    [InlineData("djF8bm9ydGh3aW5kfGNybXxkZWZhdWx0fDQy!")]
    [InlineData("v1|northwind|crm|default|42")]
    public void TryParse_RefusesWhatIsNotBase64Url(string? value)
    {
        ChangeEventResumeToken.TryParse(value, out var token).ShouldBeFalse();

        token.ShouldBeNull();
    }

    [Theory]
    [InlineData("v2|northwind|crm|default|42")]
    [InlineData("V1|northwind|crm|default|42")]
    [InlineData("v1|northwind|crm|default")]
    [InlineData("v1|northwind|crm|default|42|1")]
    [InlineData("v1||crm|default|42")]
    [InlineData("v1|northwind||default|42")]
    [InlineData("v1|northwind|crm||42")]
    [InlineData("v1|northwind|crm|default|")]
    [InlineData("v1|northwind|crm|default|-1")]
    [InlineData("v1|northwind|crm|default|+1")]
    [InlineData("v1|northwind|crm|default| 1")]
    [InlineData("v1|northwind|crm|default|1.5")]
    [InlineData("v1|northwind|crm|default|99999999999999999999")]
    public void TryParse_RefusesAnythingButTheFiveFieldsOfVersion1(string text)
    {
        ChangeEventResumeToken.TryParse(Base64Url.EncodeToString(Encoding.UTF8.GetBytes(text)), out var token).ShouldBeFalse();

        token.ShouldBeNull();
    }

    [Fact]
    public void TryParse_RefusesBytesThatAreNotUtf8()
    {
        ChangeEventResumeToken.TryParse(Base64Url.EncodeToString([0x76, 0x31, 0x7C, 0xFF, 0xFE]), out _).ShouldBeFalse();
    }

    [Fact]
    public void TryParse_RefusesAValueLongerThanAnyToken()
    {
        var value = Base64Url.EncodeToString(Encoding.UTF8.GetBytes($"v1|{new string('a', 1_000)}|crm|default|1"));

        value.Length.ShouldBeGreaterThan(ChangeEventResumeToken.MaxLength);
        ChangeEventResumeToken.TryParse(value, out _).ShouldBeFalse();
    }

    [Fact]
    public void IsOf_ComparesTheViewExactly()
    {
        var token = ChangeEventResumeToken.Create("northwind", "crm", "default", 1);

        token.IsOf("northwind", "crm", "default").ShouldBeTrue();
        token.IsOf("northwind", "crm", "staging").ShouldBeFalse();
        token.IsOf("northwind", "billing", "default").ShouldBeFalse();
        token.IsOf("contoso", "crm", "default").ShouldBeFalse();
        token.IsOf("Northwind", "crm", "default").ShouldBeFalse();
    }

    [Fact]
    public void At_MovesTheSequenceOnly()
    {
        var token = ChangeEventResumeToken.Create("northwind", "crm", "default", 1);

        token.At(9).ShouldBe(new ChangeEventResumeToken("northwind", "crm", "default", 9));
        Should.Throw<ArgumentOutOfRangeException>(() => token.At(-1));
    }
}

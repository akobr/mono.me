using _42.Platform.Storyteller.Transferring;

namespace _42.Platform.Storyteller.Backend.Core.UnitTests.Transferring;

// The folders of a purge's archives: a prefix always ends with '/', so "acme/web/" never matches "acme/web-2/".
public class ViewArchivePrefixTests
{
    [Fact]
    public void GetArchivePrefix_NamesTheFolderOfTheTarget()
    {
        ViewTransferNames.GetArchivePrefix("acme").ShouldBe("acme/");
        ViewTransferNames.GetArchivePrefix("acme", "web").ShouldBe("acme/web/");
        ViewTransferNames.GetArchivePrefix("acme", "web", "staging").ShouldBe("acme/web/staging/");
        ViewTransferNames.GetArchiveName("acme", "web", "staging", ViewTransferKind.Export, "id").ShouldStartWith(ViewTransferNames.GetArchivePrefix("acme", "web", "staging"));
    }

    [Fact]
    public void GetArchivePrefix_AViewWithoutItsProject_IsRefused()
    {
        Should.Throw<ArgumentException>(() => ViewTransferNames.GetArchivePrefix("acme", null, "staging"));
    }

    [Theory]
    [InlineData("")]
    [InlineData("/")]
    [InlineData("acme")]
    [InlineData("acme/web")]
    [InlineData("/acme/")]
    public void EnsureArchivePrefix_NotAFolder_IsRefused(string prefix)
    {
        Should.Throw<ArgumentException>(() => ViewTransferNames.EnsureArchivePrefix(prefix));
    }
}

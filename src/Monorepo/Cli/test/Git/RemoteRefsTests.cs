using _42.Monorepo.Cli.Git;
using Shouldly;
using Xunit;

namespace _42.Monorepo.Cli.UnitTests.Git;

public class RemoteRefsTests
{
    [Fact]
    public void Parse_ReadsTheBranchesAndTheCommitsOfTheTags()
    {
        var refs = RemoteRefs.Parse(
            "1111\trefs/heads/main\n2222\trefs/heads/release/Shop/v.1.0.0\r\n3333\trefs/tags/Shop/v.1.0.0\n4444\trefs/tags/v.1\n5555\trefs/tags/v.1^{}\n6666\trefs/pull/1/head\nnonsense\n");

        refs.Branches.ShouldBe(new Dictionary<string, string> { ["main"] = "1111", ["release/Shop/v.1.0.0"] = "2222" }, ignoreOrder: true);
        refs.Tags.ShouldBe(new Dictionary<string, string> { ["Shop/v.1.0.0"] = "3333", ["v.1"] = "5555" }, ignoreOrder: true);
    }

    [Fact]
    public void Parse_TakesAnEmptyRemote()
    {
        var refs = RemoteRefs.Parse(string.Empty);

        refs.Branches.ShouldBeEmpty();
        refs.Tags.ShouldBeEmpty();
    }
}

using _42.Monorepo.Cli.Triggers;
using Shouldly;
using Xunit;

namespace _42.Monorepo.Cli.UnitTests.Triggers;

public class RepositoryPathTests
{
    [Theory]
    [InlineData("src/Area/", "src/Area")]
    [InlineData("./src\\Area", "src/Area")]
    [InlineData("src//Area/../Other", "src/Other")]
    [InlineData(".", ".")]
    [InlineData("", ".")]
    [InlineData("./", ".")]
    [InlineData("../other", "../other")]
    [InlineData("/etc", "/etc")]
    public void Normalize_GivesOneFormOfAPath(string path, string expected)
    {
        RepositoryPath.Normalize(path).ShouldBe(expected);
    }

    [Theory]
    [InlineData("src/A/test", "..\\src\\A.csproj", "src/A/src/A.csproj")]
    [InlineData("src/A", "../../../outside.txt", null)]
    [InlineData("src/A", "/etc/passwd", null)]
    [InlineData("src/A", "C:\\file.txt", null)]
    public void Combine_StaysInsideOfTheRepository(string folder, string path, string? expected)
    {
        RepositoryPath.Combine(folder, path).ShouldBe(expected);
    }

    [Theory]
    [InlineData("src/A/file", "src/A", true)]
    [InlineData("src/A", "src/A", true)]
    [InlineData("src/AB", "src/A", false)]
    [InlineData("src", "src/A", false)]
    [InlineData("src/A", ".", true)]
    [InlineData("src/A", "", true)]
    public void IsAtOrBelow_ComparesWholeFolders(string path, string folder, bool expected)
    {
        RepositoryPath.IsAtOrBelow(path, folder).ShouldBe(expected);
    }
}

using _42.Monorepo.Cli.Configuration;
using Microsoft.Extensions.Configuration;
using Shouldly;
using Xunit;

namespace _42.Monorepo.Cli.UnitTests.Configuration;

public class ItemOptionsProviderTests
{
    [Theory]
    [InlineData("docs/site/")]
    [InlineData("./docs/site")]
    [InlineData(@"docs\site")]
    public void GetOptions_KnowsEveryWayToWriteAPath(string path)
    {
        var provider = CreateProvider(path);

        provider.TryGetOptions("docs/site", out var options).ShouldBeTrue();
        options.ShouldNotBeNull().Path.ShouldBe("docs/site");
        provider.GetOptions("docs/site").Name.ShouldBe("item 0");
    }

    [Fact]
    public void AnItemDefinedTwiceIsAMistakeOfTheFile()
    {
        Should.Throw<InvalidDataException>(() => CreateProvider("src/Area", "./src/Area/"))
            .Message.ShouldBe("mrepo.json: the item 'src/Area' is defined twice.");
    }

    [Fact]
    public void WithoutItems_EveryPathHasEmptyOptions()
    {
        CreateProvider().GetOptions("src/Area").Path.ShouldBe("src/Area");
    }

    private static ItemOptionsProvider CreateProvider(params string[] paths)
    {
        var values = paths
            .SelectMany((path, index) => new[]
            {
                KeyValuePair.Create($"items:{index}:path", (string?)path),
                KeyValuePair.Create($"items:{index}:name", (string?)$"item {index}"),
            });

        return new ItemOptionsProvider(new ConfigurationBuilder().AddInMemoryCollection(values).Build());
    }
}

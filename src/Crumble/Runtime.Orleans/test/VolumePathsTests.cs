using Shouldly;
using Xunit;

namespace _42.Crumble.Runtime.Orleans.UnitTests;

public class VolumePathsTests
{
    [Theory]
    [InlineData(null, "")]
    [InlineData("", "")]
    [InlineData("tenants/a", "tenants/a/")]
    [InlineData(" ", " /")]
    public void All_names_are_below_the_folder(string? rootPath, string folder)
    {
        var paths = new VolumePaths(rootPath);

        paths.GetPrefix(string.Empty).ShouldBe(folder);
        paths.GetName("in/a.txt").ShouldBe(folder + "in/a.txt");
        paths.GetPath(folder + "in/a.txt").ShouldBe("in/a.txt");
    }

    /// <summary>With an empty key of a tenant, the folder would be the one of all tenants.</summary>
    [Theory]
    [InlineData("/")]
    [InlineData("//")]
    [InlineData("/tenants")]
    [InlineData("tenants/")]
    [InlineData("tenants//")]
    [InlineData("tenants/a/")]
    [InlineData("tenants//a")]
    public void A_folder_with_an_empty_part_is_refused(string rootPath)
    {
        var exception = Should.Throw<ArgumentException>(() => new VolumePaths(rootPath));

        exception.ParamName.ShouldBe("rootPath");
        exception.Message.ShouldStartWith($"The folder '{rootPath}' has an empty part");
    }

    /// <summary>A store can have entities with such names, so a listing gives such paths.</summary>
    [Theory]
    [InlineData("/a.txt")]
    [InlineData("in//a.txt")]
    [InlineData("in/a/")]
    [InlineData("/")]
    [InlineData(".hidden/..a/b..c")]
    [InlineData(" a b%2e%2e/č#?\t😀")]
    [InlineData("http://example.com/a")]
    public void A_path_is_taken_as_it_is(string path)
    {
        new VolumePaths().GetName(path).ShouldBe(path);
        new VolumePaths().GetPrefix(path).ShouldBe(path);
        new VolumePaths().GetPath(path).ShouldBe(path);
        new VolumePaths("root").GetName(path).ShouldBe("root/" + path);
        new VolumePaths("root").GetPath("root/" + path).ShouldBe(path);
    }

    [Theory]
    [InlineData("../a.txt")]
    [InlineData("in/../a.txt")]
    [InlineData("./a.txt")]
    [InlineData("in/./a.txt")]
    [InlineData("in./a.txt")]
    [InlineData(".../a.txt")]
    [InlineData(@"..\a.txt")]
    [InlineData(@"in\a.txt")]
    [InlineData(@"\")]
    public void A_path_that_leads_elsewhere_is_refused(string path)
    {
        var paths = new VolumePaths("root");

        Should.Throw<ArgumentException>(() => paths.GetName(path)).Message.ShouldStartWith($"The path '{path}' would lead somewhere else");
        Should.Throw<ArgumentException>(() => paths.GetPrefix(path)).ParamName.ShouldBe("path");
        Should.Throw<ArgumentException>(() => new VolumePaths(path)).ParamName.ShouldBe("rootPath");
    }

    /// <summary>The prefix <c>in/a.</c> finds <c>in/a.txt</c>, but an entity cannot have this name in Azure.</summary>
    [Theory]
    [InlineData("in/a.")]
    [InlineData("in/..")]
    [InlineData(".")]
    public void Only_a_prefix_can_end_with_a_dot(string path)
    {
        var paths = new VolumePaths();

        paths.GetPrefix(path).ShouldBe(path);
        Should.Throw<ArgumentException>(() => paths.GetName(path));
        Should.Throw<ArgumentException>(() => new VolumePaths(path));
    }

    [Fact]
    public void An_entity_has_a_name()
    {
        Should.Throw<ArgumentException>(static () => new VolumePaths("root").GetName(string.Empty));
        Should.Throw<ArgumentNullException>(static () => new VolumePaths("root").GetName(null!));
        Should.Throw<ArgumentNullException>(static () => new VolumePaths("root").GetPrefix(null!));
    }
}

using Shouldly;
using Xunit;

namespace _42.Crumble.Events.Volume.AzureStorageBlobs.UnitTests;

public class VolumePrefixTests
{
    [Theory]
    [InlineData(new[] { "in/*.txt", "in/2026/*.txt", "in/2026/12/*" }, new[] { "in/" })]
    [InlineData(new[] { "in/*", "inbox/*", "in*" }, new[] { "in" })]
    [InlineData(new[] { "in/*", "inbox/*" }, new[] { "in/", "inbox/" })]
    [InlineData(new[] { "in/a.txt", "in/a.txt" }, new[] { "in/a.txt" })]
    [InlineData(new[] { "in/*", "**/*.txt" }, new[] { "" })]
    [InlineData(new[] { "in/*", null }, new[] { "" })]
    public void A_prefix_that_another_one_covers_is_left_out(string?[] filters, string[] expected)
    {
        var crumbs = filters.Select(static filter => new VolumeCrumb(On(filter), [new VolumeFilter(filter)]));

        crumbs.GetPrefixes().ShouldBe(expected);
    }

    private static EventModel<VolumeEventAttribute, string> On(string? filter) => new()
    {
        CrumbKey = "crumb",
        Event = new VolumeEventAttribute { PathFilter = filter },
        Executor = static (_, _) => Task.CompletedTask,
    };
}

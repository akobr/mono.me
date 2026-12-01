using System.Collections.Frozen;
using _42.Platform.Storyteller.Sdk.Configuring.Engine;
using Newtonsoft.Json.Linq;

namespace _42.Platform.Storyteller.Sdk.Configuring.UnitTests.Engine;

public class DocumentSectionsTests
{
    private static readonly IReadOnlySet<string> Exhibition = new[] { "Exhibition" }.ToFrozenSet(StringComparer.OrdinalIgnoreCase);

    [Fact]
    public void WithoutSections_TheContentIsTheContent()
    {
        var content = JObject.Parse("""{ "Exhibition": { "Project": "p" }, "Auth": { "Provider": "AuthKit" } }""");

        DocumentSections.Select(content, null).ShouldBeSameAs(content);
        DocumentSections.LeftOut(content, null).Count.ShouldBe(0);
    }

    [Fact]
    public void WhenNothingIsLeftOut_TheContentIsTheContent()
    {
        var content = JObject.Parse("""{ "exhibition": { "Project": "p" } }""");

        DocumentSections.Select(content, Exhibition).ShouldBeSameAs(content);
        DocumentSections.LeftOut(content, Exhibition).Count.ShouldBe(0);
    }

    [Fact]
    public void ASelection_IsACopyOfTheSections_AndTheDocumentStaysWhole()
    {
        var content = JObject.Parse("""{ "Auth": { "Provider": "AuthKit" }, "EXHIBITION": { "Project": "p" }, "Kestrel": {} }""");
        var whole = content.ToString();

        var selected = DocumentSections.Select(content, Exhibition).ShouldBeOfType<JObject>();

        selected.ShouldNotBeSameAs(content);
        selected.Properties().Select(property => property.Name).ShouldBe(["EXHIBITION"]);
        selected["EXHIBITION"]!["Project"]!.Value<string>().ShouldBe("p");
        content.ToString().ShouldBe(whole);

        // The copy is detached: changing it never reaches the document the cache keeps.
        selected["EXHIBITION"]!["Project"] = "changed";
        content["EXHIBITION"]!["Project"]!.Value<string>().ShouldBe("p");
    }

    [Fact]
    public void ContentThatIsNoObject_IsLeftAsItIs()
    {
        var content = JArray.Parse("[1, 2]");

        DocumentSections.Select(content, Exhibition).ShouldBeSameAs(content);
        DocumentSections.Select(null, Exhibition).ShouldBeNull();
        DocumentSections.LeftOut(content, Exhibition).Count.ShouldBe(0);
    }

    [Fact]
    public void TheMembersLeftOut_AreNamedAsJsonPaths_InDocumentOrder_WithoutValues()
    {
        var content = JObject.Parse("""{ "Auth": { "Provider": "secret-ish" }, "Exhibition": {}, "a b": 1, "it's": "x" }""");

        var (count, paths) = DocumentSections.LeftOut(content, Exhibition);

        count.ShouldBe(3);
        paths.ShouldBe(["$.Auth", "$['a b']", "$['it\\'s']"]);
    }

    [Fact]
    public void AtMostTwentyMembersLeftOut_AreListed_AndAllAreCounted()
    {
        var content = new JObject(Enumerable.Range(1, 25).Select(index => new JProperty($"m{index}", index)));

        var (count, paths) = DocumentSections.LeftOut(content, Exhibition);

        count.ShouldBe(25);
        paths.Count.ShouldBe(DocumentSections.MaxListed);
        paths[0].ShouldBe("$.m1");
        paths[^1].ShouldBe("$.m20");
    }
}

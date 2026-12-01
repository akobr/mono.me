using _42.Platform.Exhibition.Apps.Shared.UnitTests.Support;
using Newtonsoft.Json.Linq;

namespace _42.Platform.Exhibition.Apps.Shared.UnitTests;

// The comparison that the proofs of the stage stand on must itself find what differs.
public class JsonDifferencesTests
{
    [Fact]
    public void EqualDocuments_WhateverTheOrderOfMembersAndTheTextOfNumbers_HaveNoDifference()
    {
        var expected = JObject.Parse("""{ "a": 99.0, "b": { "x": [1, "two", null], "y": true }, "c": 100000000000 }""");
        var actual = JObject.Parse("""{ "c": 100000000000, "b": { "y": true, "x": [1.0, "two", null] }, "a": 99 }""");

        JsonDifferences.Find(expected, actual).ShouldBeEmpty();
    }

    [Fact]
    public void EveryKindOfDifference_IsFoundWithItsPath()
    {
        var expected = JObject.Parse("""{ "same": 1, "scalar": "a", "nested": { "gone": 1, "list": [1, 2], "type": "1" }, "count": [1, 2] }""");
        var actual = JObject.Parse("""{ "same": 1, "scalar": "b", "nested": { "new": 2, "list": [1, 3], "type": 1 }, "count": [1, 2, 3] }""");

        JsonDifferences.Find(expected, actual).ShouldBe(
        [
            "scalar: expected \"a\", but was \"b\"",
            "nested.gone: expected 1, but the member is missing",
            "nested.list[1]: expected 2, but was 3",
            "nested.type: expected \"1\", but was 1",
            "nested.new: not expected, but was 2",
            "count: expected [1,2], but was [1,2,3]",
        ]);
    }

    [Fact]
    public void AnEmptyDocument_DiffersFromAFullOne()
    {
        JsonDifferences.Find(new JObject(), JObject.Parse("""{ "a": 1, "b": {} }""")).Count.ShouldBe(2);
        JsonDifferences.Find(JObject.Parse("""{ "a": 1, "b": {} }"""), new JObject()).Count.ShouldBe(2);
    }

    [Fact]
    public void AnIgnoredPath_IsNotCompared()
    {
        var expected = JObject.Parse("""{ "a": { "moving": 1, "still": 1 } }""");
        var actual = JObject.Parse("""{ "a": { "moving": 2, "still": 2 } }""");

        JsonDifferences.Find(expected, actual, path => path == "a.moving").ShouldBe(["a.still: expected 1, but was 2"]);
    }

    [Fact]
    public void MemberOrder_IsFoundWhereItDiffers()
    {
        var expected = JObject.Parse("""{ "a": 1, "b": { "x": 1, "y": 2 }, "c": [{ "m": 1, "n": 2 }] }""");

        JsonDifferences.FindMemberOrder(expected, JObject.Parse("""{ "a": 2, "b": { "x": 3, "y": 4 }, "c": [{ "m": 5, "n": 6 }] }""")).ShouldBeEmpty();
        JsonDifferences.FindMemberOrder(expected, JObject.Parse("""{ "b": { "y": 2, "x": 1 }, "a": 1, "c": [{ "n": 2, "m": 1 }] }""")).ShouldBe(
        [
            "(the document): expected the members a, b, c, but they were b, a, c",
            "b: expected the members x, y, but they were y, x",
            "c[0]: expected the members m, n, but they were n, m",
        ]);
    }
}

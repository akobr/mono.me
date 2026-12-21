using _42.Testing.UI.Automation.Runtime.Scenarios;

namespace _42.Testing.UI.Automation.Runtime.UnitTests.Scenarios;

// The hash of a variant's model (ScenarioVariant.ModelHash): its canonical JSON, so the form of the file does not count
// and every value does.
public sealed class ScenarioVariantHashTests
{
    [Fact]
    public void ModelHash_IsTheSha256OfTheCanonicalJson()
    {
        var hash = Hash("""{ "$name": "only", "b": 1, "a": "x" }""");

        // sha256 of {"a":"x","b":1}
        hash.ShouldBe("sha256:" + Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData("""{"a":"x","b":1}"""u8)));
    }

    [Fact]
    public void ModelHash_DoesNotCountTheOrderOfKeys_TheLayout_CommentsOrEscapes()
    {
        var plain = Hash("""{ "$name": "only", "kind": "type", "options": { "force": true, "name": "é" } }""");

        Hash("""
            {
              "$case": 12,
              "options": {
                "name": "\u00e9", // the same letter
                "force": true,
              },
              /* the kind */ "kind": "type",
              "$name": "only",
            }
            """).ShouldBe(plain);
        Hash("""{"$name":"only","$labels":["nightly"],"kind":"type","options":{"name":"é","force":true}}""").ShouldBe(plain);
    }

    [Fact]
    public void ModelHash_CountsAValue_ANumbersText_AndTheOrderOfAnArray()
    {
        var plain = Hash("""{ "$name": "only", "kinds": ["type", "annotation"], "count": 1 }""");

        Hash("""{ "$name": "only", "kinds": ["annotation", "type"], "count": 1 }""").ShouldNotBe(plain);
        Hash("""{ "$name": "only", "kinds": ["type", "annotation"], "count": 2 }""").ShouldNotBe(plain);
        Hash("""{ "$name": "only", "kinds": ["type", "annotation"], "count": 1.0 }""").ShouldNotBe(plain);
        Hash("""{ "$name": "only", "kinds": ["type", "annotation"], "count": "1" }""").ShouldNotBe(plain);
        Hash("""{ "$name": "only", "kinds": ["type", "annotation"], "count": 1, "extra": null }""").ShouldNotBe(plain);
    }

    [Fact]
    public void ModelHash_OfAVariantWithShared_IsTheHashOfTheSameModelWrittenOut()
    {
        var shared = ScenarioModels.Parse(
                """{ "Restore": { "$shared": { "kind": "type", "configuration": { "a": 1 } }, "$variants": [{ "$name": "only", "kind": "unit", "size": 2 }] } }""",
                "Models.json")
            .VariantsOf("Restore").ShouldHaveSingleItem().ModelHash;

        shared.ShouldBe(Hash("""{ "$name": "only", "kind": "unit", "configuration": { "a": 1 }, "size": 2 }"""));
    }

    private static string Hash(string variant)
    {
        return ScenarioModels.Parse($$"""{ "Restore": [ {{variant}} ] }""", "Models.json").VariantsOf("Restore").ShouldHaveSingleItem().ModelHash;
    }
}

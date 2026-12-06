using _42.Platform.Storyteller.ChangeEvents;

namespace _42.Platform.Storyteller.Backend.Core.UnitTests.ChangeEvents;

// The "types" of the watch and of a webhook: kinds take every type of the kind (also one added later), short types only
// themselves; anything else is refused with the value as written.
public class ChangeEventTypeFilterTests
{
    private const string AnnotationCreated = "net.42for.storyteller.annotation.created";
    private const string AnnotationDeleted = "net.42for.storyteller.annotation.deleted";
    private const string ConfigurationChanged = "net.42for.storyteller.configuration.changed";
    private const string KeyValueChanged = "net.42for.storyteller.keyvalue.changed";

    // A type of a later version, which a filter of its kind takes too.
    private const string AnnotationMoved = "net.42for.storyteller.annotation.moved";

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData(" , ,")]
    public void TryParse_NothingGiven_GivesNoFilter(string? value)
    {
        ChangeEventTypeFilter.TryParse(value, out var filter, out var invalidValue).ShouldBeTrue();

        filter.ShouldBeNull();
        invalidValue.ShouldBeNull();
    }

    [Fact]
    public void TryParse_EmptyList_GivesNoFilter()
    {
        ChangeEventTypeFilter.TryParse([], out var filter, out var invalidValue).ShouldBeTrue();

        filter.ShouldBeNull();
        invalidValue.ShouldBeNull();
    }

    [Fact]
    public void TryParse_Kind_TakesEveryTypeOfTheKind()
    {
        ChangeEventTypeFilter.TryParse("annotation", out var filter, out _).ShouldBeTrue();

        filter.ShouldNotBeNull().Kinds.ShouldBe([ChangeKind.Annotation]);
        filter.Matches(AnnotationCreated).ShouldBeTrue();
        filter.Matches(AnnotationDeleted).ShouldBeTrue();
        filter.Matches(AnnotationMoved).ShouldBeTrue();
        filter.Matches(ConfigurationChanged).ShouldBeFalse();
        filter.Matches(KeyValueChanged).ShouldBeFalse();
    }

    [Fact]
    public void TryParse_ShortType_TakesThatTypeOnly()
    {
        ChangeEventTypeFilter.TryParse("annotation.deleted", out var filter, out _).ShouldBeTrue();

        filter.ShouldNotBeNull().Kinds.ShouldBe([ChangeKind.Annotation]);
        filter.Matches(AnnotationDeleted).ShouldBeTrue();
        filter.Matches(AnnotationCreated).ShouldBeFalse();
        filter.Matches(AnnotationMoved).ShouldBeFalse();
        filter.Matches(ConfigurationChanged).ShouldBeFalse();
    }

    [Fact]
    public void TryParse_ListOfKindsAndTypes_InAnyCaseWithSpaces_TakesEachOfThem()
    {
        ChangeEventTypeFilter.TryParse(" Configuration , KEYVALUE,annotation.Purged,, ", out var filter, out var invalidValue).ShouldBeTrue();

        invalidValue.ShouldBeNull();
        filter.ShouldNotBeNull().Kinds.ShouldBe([ChangeKind.Configuration, ChangeKind.KeyValue, ChangeKind.Annotation], ignoreOrder: true);
        filter.Matches(ConfigurationChanged).ShouldBeTrue();
        filter.Matches(KeyValueChanged).ShouldBeTrue();
        filter.Matches("net.42for.storyteller.annotation.purged").ShouldBeTrue();
        filter.Matches(AnnotationCreated).ShouldBeFalse();
    }

    // A webhook stores its types as a list.
    [Fact]
    public void TryParse_List_TakesEachValue()
    {
        ChangeEventTypeFilter.TryParse(["keyvalue.changed", " Annotation "], out var filter, out _).ShouldBeTrue();

        filter.ShouldNotBeNull().Kinds.ShouldBe([ChangeKind.KeyValue, ChangeKind.Annotation], ignoreOrder: true);
        filter.Matches(KeyValueChanged).ShouldBeTrue();
        filter.Matches(AnnotationMoved).ShouldBeTrue();
        filter.Matches(ConfigurationChanged).ShouldBeFalse();
    }

    [Theory]
    [InlineData("annotations", "annotations")]
    [InlineData("annotation, secret", "secret")]
    [InlineData("annotation.moved", "annotation.moved")]
    [InlineData("configuration.updated", "configuration.updated")]
    [InlineData("net.42for.storyteller.annotation.created", "net.42for.storyteller.annotation.created")]
    [InlineData("keyvalue.changed, Key-Value ", "Key-Value")]
    [InlineData("*", "*")]
    public void TryParse_UnknownValue_IsRefusedWithTheValueAsWritten(string value, string expected)
    {
        ChangeEventTypeFilter.TryParse(value, out var filter, out var invalidValue).ShouldBeFalse();

        invalidValue.ShouldBe(expected);
        filter.ShouldBeNull();
    }

    [Fact]
    public void TryParse_UnknownValueInAList_IsRefused()
    {
        ChangeEventTypeFilter.TryParse(["configuration", "Secrets"], out var filter, out var invalidValue).ShouldBeFalse();

        invalidValue.ShouldBe("Secrets");
        filter.ShouldBeNull();
    }

    [Fact]
    public void All_TakesEveryKnownAndLaterType()
    {
        var filter = ChangeEventTypeFilter.All;

        filter.Kinds.ShouldBe(ChangeEventTypes.Kinds, ignoreOrder: true);

        foreach (var type in ChangeEventTypes.ShortTypes.Select(ChangeEventTypes.ToFullType).Append(AnnotationMoved))
        {
            filter.Matches(type).ShouldBeTrue(type);
        }

        filter.Matches("net.42for.storyteller.template.changed").ShouldBeFalse("no kind is named template");
        filter.Matches("com.example.annotation.created").ShouldBeFalse("a type of another producer");
    }

    [Fact]
    public void ForKinds_TakesTheTypesOfThoseKinds()
    {
        var filter = ChangeEventTypeFilter.ForKinds([ChangeKind.Configuration, ChangeKind.KeyValue]);

        filter.Kinds.ShouldBe([ChangeKind.Configuration, ChangeKind.KeyValue], ignoreOrder: true);
        filter.Matches(ConfigurationChanged).ShouldBeTrue();
        filter.Matches(KeyValueChanged).ShouldBeTrue();
        filter.Matches(AnnotationCreated).ShouldBeFalse();
    }

    // A caller that may read only some kinds keeps only their part of its filter.
    [Fact]
    public void Restrict_KeepsTheKindsAndTypesOfTheAllowedKinds()
    {
        ChangeEventTypeFilter.TryParse("annotation.created, configuration, keyvalue", out var filter, out _).ShouldBeTrue();

        var restricted = filter.ShouldNotBeNull().Restrict([ChangeKind.Annotation, ChangeKind.Configuration]);

        restricted.Kinds.ShouldBe([ChangeKind.Annotation, ChangeKind.Configuration], ignoreOrder: true);
        restricted.Matches(AnnotationCreated).ShouldBeTrue();
        restricted.Matches(AnnotationDeleted).ShouldBeFalse();
        restricted.Matches(ConfigurationChanged).ShouldBeTrue();
        restricted.Matches(KeyValueChanged).ShouldBeFalse();
        ChangeEventTypeFilter.All.Restrict([]).Kinds.ShouldBeEmpty();
    }

    [Theory]
    [InlineData("net.42for.storyteller.annotation.created", ChangeKind.Annotation)]
    [InlineData("annotation.created", ChangeKind.Annotation)]
    [InlineData("net.42for.storyteller.annotation.moved", ChangeKind.Annotation)]
    [InlineData("net.42for.storyteller.configuration.changed", ChangeKind.Configuration)]
    [InlineData("keyvalue.changed", ChangeKind.KeyValue)]
    public void GetKind_TakesTheKindFromTheFirstSegment(string type, ChangeKind kind)
    {
        ChangeEventTypes.GetKind(type).ShouldBe(kind);
    }

    [Theory]
    [InlineData("annotation")]
    [InlineData("template.changed")]
    [InlineData("net.42for.storyteller.")]
    [InlineData("")]
    public void GetKind_OfNoKnownKind_IsNull(string type)
    {
        ChangeEventTypes.GetKind(type).ShouldBeNull();
    }

    [Fact]
    public void ShortAndFullTypes_ConvertBothWays()
    {
        ChangeEventTypes.ToFullType("keyvalue.changed").ShouldBe(KeyValueChanged);
        ChangeEventTypes.ToShortType(KeyValueChanged).ShouldBe("keyvalue.changed");
        ChangeEventTypes.ToShortType("keyvalue.changed").ShouldBe("keyvalue.changed");
        ChangeEventTypes.ShortTypes.ShouldBe(
        [
            "annotation.created",
            "annotation.updated",
            "annotation.deleted",
            "annotation.restored",
            "annotation.purged",
            "configuration.changed",
            "keyvalue.changed",
        ]);

        foreach (var kind in ChangeEventTypes.Kinds)
        {
            ChangeEventTypes.TryParseKind(ChangeEventTypes.GetKindName(kind).ToUpperInvariant(), out var parsed).ShouldBeTrue();
            parsed.ShouldBe(kind);
        }
    }
}

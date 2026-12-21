using _42.Testing.UI.Automation.Runtime.Scenarios;
using _42.Testing.UI.Automation.Runtime.TUnit.UnitTests.Fixtures;

namespace _42.Testing.UI.Automation.Runtime.TUnit.UnitTests;

public sealed class TestIdentityFactoryTests
{
    [Fact]
    public void CreateId_IsAssemblyClassAndMethod()
    {
        TestIdentityFactory.CreateId("42.Sample", "_42.Sample.Tests.SignInTests", "SignIn", "SignIn")
            .ShouldBe("42.Sample/_42.Sample.Tests.SignInTests/SignIn");
        TestIdentityFactory.CreateId("42.Sample", "_42.Sample.Tests.SignInTests", "SignIn", null)
            .ShouldBe("42.Sample/_42.Sample.Tests.SignInTests/SignIn");
    }

    [Fact]
    public void CreateId_AddsTheDisplayNameOfADataDrivenCase()
    {
        TestIdentityFactory.CreateId("42.Sample", "_42.Sample.DataTests", "Data", "Data(1, one)")
            .ShouldBe("42.Sample/_42.Sample.DataTests/Data/Data(1, one)");
    }

    [Fact]
    public void CreateId_AddsAHashOfTheInstance_ForATestThatRunsAsSeveral()
    {
        // TUnit's TestIds of two repetitions, and of two rows whose arguments format the same.
        var first = TestIdentityFactory.CreateId("42.Sample", "_42.Sample.DataTests", "Data", "Data", "_42.Sample.DataTests.1.1.Data.1.1.0");
        var second = TestIdentityFactory.CreateId("42.Sample", "_42.Sample.DataTests", "Data", "Data", "_42.Sample.DataTests.1.1.Data.1.1.1");
        var row = TestIdentityFactory.CreateId("42.Sample", "_42.Sample.DataTests", "Data", "Data(Item)", "_42.Sample.DataTests.1.1.Data(Item).1.1.0");
        var sameText = TestIdentityFactory.CreateId("42.Sample", "_42.Sample.DataTests", "Data", "Data(Item)", "_42.Sample.DataTests.1.1.Data(Item).2.1.0");

        first.ShouldMatch(@"^42\.Sample/_42\.Sample\.DataTests/Data#[0-9a-f]{8}$");
        row.ShouldMatch(@"^42\.Sample/_42\.Sample\.DataTests/Data/Data\(Item\)#[0-9a-f]{8}$");
        new[] { first, second, row, sameText }.Distinct().Count().ShouldBe(4);
        TestIdentityFactory.CreateId("42.Sample", "_42.Sample.DataTests", "Data", "Data", "_42.Sample.DataTests.1.1.Data.1.1.0").ShouldBe(first);
    }

    [Theory]
    [InlineData(0, 0, 0, false)]
    [InlineData(2, 0, 0, true)]
    [InlineData(0, 1, 0, true)]
    [InlineData(0, 0, 3, true)]
    public void IsOneOfSeveral_IsADataRowOrARepetition(int methodArguments, int classArguments, int repeats, bool expected)
    {
        TestIdentityFactory.IsOneOfSeveral(methodArguments, classArguments, repeats).ShouldBe(expected);
    }

    [Fact]
    public void FindCases_ReadsTheMethodTheClassAndItsBaseClasses()
    {
        var cases = TestIdentityFactory.FindCases(typeof(LinkedTests), nameof(LinkedTests.Linked));

        cases.ShouldBe(
        [
            new TestCaseLink("12", null),
            new TestCaseLink("TC-34", "Testiny"),
            new TestCaseLink("56", null),
            new TestCaseLink("78", null),
        ],
        ignoreOrder: true);
    }

    [Fact]
    public void FindCases_IsEmpty_WithoutTestCase()
    {
        TestIdentityFactory.FindCases(typeof(TestIdentityFactoryTests), nameof(FindCases_IsEmpty_WithoutTestCase)).ShouldBeEmpty();
    }

    [Fact]
    public void FindVariant_FindsTheVariant_ByItsDisplayName()
    {
        var variant = TestIdentityFactory.FindVariant(typeof(VariantTests), nameof(VariantTests.Restore), "Restore(annotation)").ShouldNotBeNull();

        variant.Name.ShouldBe("annotation");
        variant.Index.ShouldBe(1);
        TestIdentityFactory.FindVariant(typeof(VariantTests), nameof(VariantTests.Restore), "Restore").ShouldBeNull();
        TestIdentityFactory.FindVariant(typeof(VariantTests), nameof(VariantTests.Restore), "Restore(missing)").ShouldBeNull();
        TestIdentityFactory.FindVariant(typeof(VariantTests), nameof(VariantTests.Restore), null).ShouldBeNull();
        TestIdentityFactory.FindVariant(typeof(VariantTests), "History", "History(annotation)").ShouldBeNull();
        TestIdentityFactory.FindVariant(typeof(LinkedTests), nameof(LinkedTests.Linked), "Linked(annotation)").ShouldBeNull();
    }

    [Fact]
    public void FindVariant_IsNull_ForAFileThatDoesNotParse()
    {
        TestIdentityFactory.FindVariant(typeof(BrokenTests), nameof(BrokenTests.Restore), "Restore(type)").ShouldBeNull();
    }

    [Fact]
    public void AVariantsId_IsTheMethodAndItsName_WithoutAHash()
    {
        var variant = Variant("Restore(type)");

        TestIdentityFactory.IsOneOfSeveral(methodArguments: 1, classArguments: 0, repeats: 0, variant).ShouldBeFalse();
        TestIdentityFactory.IsOneOfSeveral(methodArguments: 1, classArguments: 0, repeats: 0).ShouldBeTrue();

        var identity = TestIdentityFactory.Create(typeof(VariantTests), nameof(VariantTests.Restore), "Restore(type)", instanceId: null, [], variant);

        identity.Id.ShouldBe($"42.Testing.UI.Automation.Runtime.TUnit.UnitTests/{typeof(VariantTests).FullName}/Restore/Restore(type)");
        identity.DisplayName.ShouldBe("Restore(type)");
        identity.MethodName.ShouldBe("Restore");
        identity.ClassName.ShouldBe(typeof(VariantTests).FullName);
        identity.Variant.ShouldBe("type");
        TestIdentityFactory.Create(typeof(VariantTests), nameof(VariantTests.Restore), "Restore", instanceId: null, [], variant: null).Variant.ShouldBeNull();
    }

    [Theory]
    [InlineData(1, 0)]
    [InlineData(0, 3)]
    public void AVariantsId_KeepsTheHash_OfClassRowsAndRepetitions(int classArguments, int repeats)
    {
        var variant = Variant("Restore(type)");

        TestIdentityFactory.IsOneOfSeveral(methodArguments: 1, classArguments, repeats, variant).ShouldBeTrue();

        var first = TestIdentityFactory.Create(typeof(VariantTests), nameof(VariantTests.Restore), "Restore(type)", "VariantTests.1.1.Restore(type).1.1.0", [], variant).Id;
        var second = TestIdentityFactory.Create(typeof(VariantTests), nameof(VariantTests.Restore), "Restore(type)", "VariantTests.2.1.Restore(type).1.1.1", [], variant).Id;

        first.ShouldMatch(@"/Restore/Restore\(type\)#[0-9a-f]{8}$");
        second.ShouldNotBe(first);
    }

    [Fact]
    public void AVariantsId_StaysTheSame_WhenItsFileIsReorderedOrExtended()
    {
        var before = ScenarioModels.Parse("""{ "Restore": [{ "$name": "type" }, { "$name": "annotation" }] }""", "VariantTests.json");
        var after = ScenarioModels.Parse("""{ "Restore": [{ "$name": "descendant" }, { "$name": "annotation" }, { "$name": "type" }] }""", "VariantTests.json");

        foreach (var name in new[] { "type", "annotation" })
        {
            IdOf(before, name).ShouldBe(IdOf(after, name));
        }

        // TUnit's TestId counts the rows: without the models the hash would move with them.
        IdOf(before, "type", variants: false).ShouldNotBe(IdOf(after, "type", variants: false));
    }

    [Fact]
    public void CasesOf_IsTheVariantsCase_InPlaceOfTheMethodsAndTheClasss()
    {
        var withCase = Variant("Restore(type)");
        var withoutCase = Variant("Restore(annotation)");

        TestIdentityFactory.CasesOf(typeof(VariantTests), nameof(VariantTests.Restore), withCase).ShouldBe([new TestCaseLink("491", null)]);
        TestIdentityFactory.CasesOf(typeof(VariantTests), nameof(VariantTests.Restore), withoutCase).ShouldBe([new TestCaseLink("12", null), new TestCaseLink("56", null)], ignoreOrder: true);
        TestIdentityFactory.CasesOf(typeof(VariantTests), nameof(VariantTests.Restore), null).ShouldBe(TestIdentityFactory.FindCases(typeof(VariantTests), nameof(VariantTests.Restore)));
        TestIdentityFactory.Create(typeof(VariantTests), nameof(VariantTests.Restore), "Restore(type)", null, [], withCase).Cases.ShouldBe([new TestCaseLink("491", null)]);
    }

    [Fact]
    public void AVariantsLabels_AreAmongItsCategories()
    {
        var identity = TestIdentityFactory.Create(typeof(VariantTests), nameof(VariantTests.Restore), "Restore(annotation)", null, ["Area-Schemas", "Smoke"], Variant("Restore(annotation)"));

        identity.Categories.ShouldBe(["Area-Schemas", "Smoke", "Nightly"]);
    }

    private static ScenarioVariant Variant(string displayName)
    {
        return TestIdentityFactory.FindVariant(typeof(VariantTests), nameof(VariantTests.Restore), displayName).ShouldNotBeNull();
    }

    // The id of the variant as Create(TestContext) builds it, with a TestId that counts the rows as TUnit's does.
    private static string IdOf(ScenarioModelFile file, string name, bool variants = true)
    {
        var displayName = $"Restore({name})";
        var variant = TestIdentityFactory.FindVariant(file, nameof(VariantTests.Restore), displayName).ShouldNotBeNull();
        var testId = $"{typeof(VariantTests).FullName}.1.1.{displayName}.1.{variant.Index + 1}.0";
        var found = variants ? variant : null;

        return TestIdentityFactory.Create(
            typeof(VariantTests),
            nameof(VariantTests.Restore),
            displayName,
            TestIdentityFactory.IsOneOfSeveral(methodArguments: 1, classArguments: 0, repeats: 0, found) ? testId : null,
            [],
            found).Id;
    }

    [TestCase(78)]
    public abstract class LinkedTestsBase
    {
    }

    [TestCase(56)]
    public sealed class LinkedTests : LinkedTestsBase
    {
        [TestCase(12)]
        [TestCase("TC-34", System = "Testiny")]
        [TestCase(12)]
        public void Linked()
        {
        }
    }
}

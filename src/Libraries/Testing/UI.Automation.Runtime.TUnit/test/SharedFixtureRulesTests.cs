using TUnit.Core;

namespace _42.Testing.UI.Automation.Runtime.TUnit.UnitTests;

// The rules of how test classes take their shared fixtures, on sample classes: one per problem, a clean class and a
// property of a base class. Nothing is created: the attributes are read by reflection.
public sealed class SharedFixtureRulesTests
{
    private const string Constructor = "its constructor has parameters. A class argument changes the ids of the class's tests, and a test whose argument cannot be made is missing from results.jsonl. Take a fixture through a property: [ClassDataSource<T>(Shared = SharedType.Keyed, Key = \"…\")] public required T … { get; init; }";

    private const string Unkeyed = "a shared fixture needs [ClassDataSource<T>(Shared = SharedType.Keyed, Key = \"…\")]; without it each test sets the fixture up again, or never.";

    [Fact]
    public void Check_FindsNothing_InAClassThatTakesItsFixtureThroughAKeyedProperty()
    {
        SharedFixtureRules.Check(typeof(SharedFixtureRulesTests).Assembly).ShouldNotContain(problem => problem.Contains(nameof(CleanTests), StringComparison.Ordinal));
        SharedFixtureRules.Check([typeof(CleanTests), typeof(InheritedTests)]).ShouldBeEmpty();
    }

    [Fact]
    public void Check_RefusesAConstructorWithParameters()
    {
        SharedFixtureRules.Check([typeof(ConstructorTests)]).ShouldBe([$"{typeof(ConstructorTests).FullName}: {Constructor}"]);
    }

    [Fact]
    public void Check_RefusesAFixturePropertyWithoutAKeyedAttribute_AlsoOfABaseClass()
    {
        SharedFixtureRules.Check([typeof(UnkeyedTests), typeof(InheritedUnkeyedTests)]).ShouldBe(
        [
            $"{typeof(InheritedUnkeyedTests).FullName}.{nameof(UnkeyedBase.FromTheBase)}: {Unkeyed}",
            $"{typeof(UnkeyedTests).FullName}.{nameof(UnkeyedTests.EmptyKey)}: {Unkeyed}",
            $"{typeof(UnkeyedTests).FullName}.{nameof(UnkeyedTests.NoAttribute)}: {Unkeyed}",
            $"{typeof(UnkeyedTests).FullName}.{nameof(UnkeyedTests.PerSession)}: {Unkeyed}",
        ]);
    }

    // Only the concrete classes of AutomationTest are test classes; another constructor is not the rule's business.
    [Fact]
    public void Check_ReadsOnlyConcreteTestClasses()
    {
        SharedFixtureRules.Check([typeof(UnkeyedBase), typeof(NoTest), typeof(SampleFixture)]).ShouldBeEmpty();
    }

    // The assembly's own test classes are read too, with the problems of each class.
    [Fact]
    public void Check_OfAnAssembly_ReadsItsTestClasses()
    {
        var problems = SharedFixtureRules.Check(typeof(SharedFixtureRulesTests).Assembly);

        problems.ShouldContain($"{typeof(ConstructorTests).FullName}: {Constructor}");
        problems.ShouldContain($"{typeof(UnkeyedTests).FullName}.{nameof(UnkeyedTests.NoAttribute)}: {Unkeyed}");
    }

    [Fact]
    public void KeysOf_IsTheKeysOfTheClassAndItsBaseClasses_SortedOrdinally_EachOnce()
    {
        SharedFixtureRules.KeysOf(typeof(CleanTests)).ShouldBe(["annotation-queries"]);
        SharedFixtureRules.KeysOf(typeof(InheritedTests)).ShouldBe(["Upper", "annotation-queries", "b-views"]);
        SharedFixtureRules.KeysOf(typeof(UnkeyedTests)).ShouldBeEmpty();
        SharedFixtureRules.KeysOf(typeof(NoTest)).ShouldBeEmpty();
    }

    [Fact]
    public void IdentityOf_NamesTheFixtureByItsAssemblyClassAndKey()
    {
        var identity = SharedFixture.IdentityOf(typeof(SampleFixture), "annotation-queries");

        identity.Id.ShouldBe($"42.Testing.UI.Automation.Runtime.TUnit.UnitTests/{typeof(SampleFixture).FullName}/annotation-queries");
        identity.DisplayName.ShouldBe("annotation-queries");
        identity.ClassName.ShouldBe(typeof(SampleFixture).FullName);
        identity.MethodName.ShouldBe("annotation-queries");
        identity.Assembly.ShouldBe("42.Testing.UI.Automation.Runtime.TUnit.UnitTests");
        identity.Categories.ShouldBeEmpty();
        identity.Cases.ShouldBeEmpty();
        identity.Variant.ShouldBeNull();
    }

    // No session (no target, a replay, a start that failed): nothing is set up, and an empty key is not refused either.
    [Fact]
    public async Task InitializeAsync_WithoutASession_ReturnsAtOnce()
    {
        var fixture = new SampleFixture();

        await fixture.InitializeAsync();

        fixture.SetUps.ShouldBe(0);
    }

    public sealed class SampleFixture : SharedFixture
    {
        public int SetUps { get; private set; }

        protected override Task SetUpAsync(TestScope scope, CancellationToken cancellationToken)
        {
            SetUps++;
            return Task.CompletedTask;
        }
    }

    public sealed class CleanTests : AutomationTest
    {
        [ClassDataSource<SampleFixture>(Shared = SharedType.Keyed, Key = "annotation-queries")]
        public required SampleFixture Queries { get; init; }
    }

    public abstract class KeyedBase : AutomationTest
    {
        [ClassDataSource<SampleFixture>(Shared = SharedType.Keyed, Key = "b-views")]
        public required SampleFixture Views { get; init; }

        [ClassDataSource<SampleFixture>(Shared = SharedType.Keyed, Key = "annotation-queries")]
        public required SampleFixture QueriesOfTheBase { get; init; }
    }

    public sealed class InheritedTests : KeyedBase
    {
        [ClassDataSource<SampleFixture>(Shared = SharedType.Keyed, Key = "annotation-queries")]
        public required SampleFixture Queries { get; init; }

        [ClassDataSource<SampleFixture>(Shared = SharedType.Keyed, Key = "Upper")]
        public required SampleFixture Upper { get; init; }
    }

    public sealed class ConstructorTests(SampleFixture queries) : AutomationTest
    {
        public SampleFixture Read()
        {
            return queries;
        }
    }

    public sealed class UnkeyedTests : AutomationTest
    {
        [ClassDataSource<SampleFixture>(Shared = SharedType.PerTestSession)]
        public required SampleFixture PerSession { get; init; }

        [ClassDataSource<SampleFixture>(Shared = SharedType.Keyed)]
        public required SampleFixture EmptyKey { get; init; }

        public SampleFixture? NoAttribute { get; init; }

        // Not a fixture: the rule reads only properties of a SharedFixture type.
        public string? Name { get; init; }
    }

    public abstract class UnkeyedBase : AutomationTest
    {
        public SampleFixture? FromTheBase { get; init; }
    }

    public sealed class InheritedUnkeyedTests : UnkeyedBase;

    public sealed class NoTest(SampleFixture queries)
    {
        public SampleFixture? Queries { get; } = queries;
    }
}

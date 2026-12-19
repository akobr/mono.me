using TUnit.Core;

namespace _42.Testing.UI.Automation.Runtime.TUnit.UnitTests.Fixtures;

// A test with variants (VariantTests.json): one with a $case, one with $labels, one with $skip. The method and the class
// link cases too, which only the variants without a $case take.
[TestCase(56)]
public sealed class VariantTests
{
    public static IEnumerable<TestDataRow<KindModel>> Kinds()
    {
        return JsonModels.Read<KindModel>(typeof(VariantTests), nameof(Restore));
    }

    [Test]
    [MethodDataSource(nameof(Kinds))]
    [TestCase(12)]
    public Task Restore(KindModel model)
    {
        ArgumentNullException.ThrowIfNull(model);
        return Task.CompletedTask;
    }
}

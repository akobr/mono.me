using TUnit.Core;

namespace _42.Testing.UI.Automation.Runtime.TUnit.UnitTests.Fixtures;

// TUnit names every test of the class by its [DisplayName], the rows of a data source too.
[DisplayName("Named")]
public sealed class NamedClassTests
{
    public static IEnumerable<TestDataRow<KindModel>> Kinds()
    {
        return JsonModels.Read<KindModel>(typeof(NamedClassTests), nameof(Restore));
    }

    [Test]
    [MethodDataSource(nameof(Kinds))]
    public Task Restore(KindModel model)
    {
        ArgumentNullException.ThrowIfNull(model);
        return Task.CompletedTask;
    }
}

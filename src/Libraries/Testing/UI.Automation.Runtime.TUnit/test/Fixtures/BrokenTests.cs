using TUnit.Core;

namespace _42.Testing.UI.Automation.Runtime.TUnit.UnitTests.Fixtures;

// A class whose file does not parse (BrokenTests.json): its second variant has no $name.
public sealed class BrokenTests
{
    public static IEnumerable<TestDataRow<KindModel>> Kinds()
    {
        return JsonModels.Read<KindModel>(typeof(BrokenTests), nameof(Restore));
    }

    [Test]
    [MethodDataSource(nameof(Kinds))]
    public Task Restore(KindModel model)
    {
        ArgumentNullException.ThrowIfNull(model);
        return Task.CompletedTask;
    }
}

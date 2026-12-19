using TUnit.Core;

namespace _42.Testing.UI.Automation.Runtime.TUnit.UnitTests.Fixtures;

// Every problem JsonModels.Read finds in a class whose file parses (TroubledTests.json): a [DisplayName] on Restore, a
// variant that does not bind, keys without a public [Test] method (Helper is private and no test, Missing is no method),
// and a test, Other, without a key.
public sealed class TroubledTests
{
    public static IEnumerable<TestDataRow<KindModel>> Kinds()
    {
        return JsonModels.Read<KindModel>(typeof(TroubledTests), nameof(Restore));
    }

    public static IEnumerable<TestDataRow<KindModel>> OtherKinds()
    {
        return JsonModels.Read<KindModel>(typeof(TroubledTests), nameof(Other));
    }

    [Test]
    [DisplayName("Restore of $model")]
    [MethodDataSource(nameof(Kinds))]
    public Task Restore(KindModel model)
    {
        ArgumentNullException.ThrowIfNull(model);
        return Task.CompletedTask;
    }

    [Test]
    [MethodDataSource(nameof(OtherKinds))]
    public Task Other(KindModel model)
    {
        ArgumentNullException.ThrowIfNull(model);
        return Task.CompletedTask;
    }

    private void Helper()
    {
    }
}

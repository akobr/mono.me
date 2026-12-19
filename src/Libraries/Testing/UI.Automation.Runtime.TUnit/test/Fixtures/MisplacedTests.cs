using TUnit.Core;

namespace _42.Testing.UI.Automation.Runtime.TUnit.UnitTests.Fixtures;

// A class whose file is in a folder that does not match its namespace (Elsewhere/MisplacedTests.json).
public sealed class MisplacedTests
{
    public static IEnumerable<TestDataRow<KindModel>> Kinds()
    {
        return JsonModels.Read<KindModel>(typeof(MisplacedTests), nameof(Restore));
    }

    [Test]
    [MethodDataSource(nameof(Kinds))]
    public Task Restore(KindModel model)
    {
        ArgumentNullException.ThrowIfNull(model);
        return Task.CompletedTask;
    }
}

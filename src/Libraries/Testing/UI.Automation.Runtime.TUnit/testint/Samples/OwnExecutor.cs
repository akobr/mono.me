using TUnit.Core;
using TUnit.Core.Interfaces;

namespace _42.Testing.UI.Automation.Runtime.TUnit.IntegrationTests.Samples;

// The executor a test has of its own; the body reads Value, so its text shows whether it ran here.
public sealed class OwnExecutor : ITestExecutor
{
    public const string Name = "own executor";

    public static readonly AsyncLocal<string?> Value = new();

    public async ValueTask ExecuteTest(TestContext context, Func<ValueTask> action)
    {
        Value.Value = Name;
        await action();
    }
}

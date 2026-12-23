using TUnit.Core;
using TUnit.Core.Interfaces;

namespace _42.Testing.UI.Automation.Runtime.TUnit.IntegrationTests.Samples;

// A retry rule of a project: one more attempt, only for a FormatException. It sorts before [ConfiguredRetry].
[AttributeUsage(AttributeTargets.Method)]
public sealed class RetryOnFormatExceptionAttribute : Attribute, ITestDiscoveryEventReceiver, IScopedAttribute
{
    public Type ScopeType => typeof(RetryAttribute);

    public int Order => -2;

    public ValueTask OnTestDiscovered(DiscoveredTestContext context)
    {
        context.SetRetryLimit(1, static (_, exception, _) => Task.FromResult(exception is FormatException));
        return default;
    }
}

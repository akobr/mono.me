using TUnit.Core;

namespace _42.Testing.UI.Automation.Runtime.TUnit.IntegrationTests.Samples;

// An own hook of the class and then the cleanup fail after a passed body: TUnit has two exceptions, and the cleanup's
// decides the result and whether the test runs again.
[Explicit]
public sealed class HookAndCleanUpSample : AutomationTest
{
    [After(HookType.Test)]
    public void FailToo()
    {
        throw new InvalidOperationException("The own hook failed.");
    }

    [Test]
    [RetryOnFormatException]
    public void WithoutASecret()
    {
    }

    [Test]
    [RetryOnFormatException]
    public void WithASecret()
    {
        Scope.AddSecret(SecretSample.Secret);
    }

    // The adapter's own rule never runs a data conflict again.
    [Test]
    public void AsADataConflict()
    {
    }

    protected override Task CleanUpAsync()
    {
        throw TestContext.Current?.Metadata.TestDetails.MethodName switch
        {
            nameof(WithASecret) => new FormatException($"The date of {SecretSample.Secret} is none."),
            nameof(WithoutASecret) => new FormatException("The date is none."),
            _ => new DataConflictException("The key exists already."),
        };
    }
}

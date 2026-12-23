using TUnit.Core;

namespace _42.Testing.UI.Automation.Runtime.TUnit.IntegrationTests.Samples;

// The cleanup of a passed body fails, and a retry rule of the project reads the type of its exception, which TUnit wraps.
[Explicit]
public sealed class RetriedCleanUpSample : AutomationTest
{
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

    [Test]
    [RetryOnFormatException]
    public void OfARuleThatDoesNotRetry()
    {
    }

    protected override Task CleanUpAsync()
    {
        throw TestContext.Current?.Metadata.TestDetails.MethodName switch
        {
            nameof(WithASecret) => new FormatException($"The date of {SecretSample.Secret} is none."),
            nameof(WithoutASecret) => new FormatException("The date is none."),
            _ => new InvalidOperationException("The date was not deleted."),
        };
    }
}

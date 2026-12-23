using TUnit.Core;

namespace _42.Testing.UI.Automation.Runtime.TUnit.IntegrationTests.Samples;

// The cleanup fails with the secret in its text: after a body that passed, which fails the attempt, and after one that
// failed, which only logs it.
[Explicit]
public sealed class SecretCleanUpSample : AutomationTest
{
    [Test]
    public void AfterAPassedBody()
    {
        Scope.AddSecret(SecretSample.Secret);
    }

    [Test]
    public void AfterAFailedBody()
    {
        Scope.AddSecret(SecretSample.Secret);
        throw new InvalidOperationException("The body failed.");
    }

    protected override Task CleanUpAsync()
    {
        throw new InvalidOperationException($"The machine of {SecretSample.Secret} was not deleted.");
    }
}

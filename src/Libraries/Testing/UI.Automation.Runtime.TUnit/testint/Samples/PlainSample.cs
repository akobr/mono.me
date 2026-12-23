using TUnit.Core;

namespace _42.Testing.UI.Automation.Runtime.TUnit.IntegrationTests.Samples;

// Tests that register a secret and end without it in their text.
[Explicit]
public sealed class PlainSample : AutomationTest
{
    public const string Failure = "The row did not show.";

    public const string InnerFailure = "The list was empty.";

    public const string Reason = "The sample skips itself.";

    [Test]
    public void Fails()
    {
        Scope.AddSecret(SecretSample.Secret);
        throw new FormatException(Failure, new InvalidOperationException(InnerFailure));
    }

    [Test]
    public void IsSkipped()
    {
        Scope.AddSecret(SecretSample.Secret);
        Skip.Test(Reason);
    }
}

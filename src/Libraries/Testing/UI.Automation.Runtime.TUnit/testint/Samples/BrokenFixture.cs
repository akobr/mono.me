namespace _42.Testing.UI.Automation.Runtime.TUnit.IntegrationTests.Samples;

// A set-up that leaves a file and then throws.
public sealed class BrokenFixture : SharedFixture
{
    public const string SharedKey = "broken";

    public const string Failure = "The sample's set-up broke.";

    protected override async Task SetUpAsync(TestScope scope, CancellationToken cancellationToken)
    {
        await scope.AttachTextAsync("broken.txt", "made before the failure", cancellationToken: cancellationToken);
        throw new InvalidOperationException(Failure);
    }
}

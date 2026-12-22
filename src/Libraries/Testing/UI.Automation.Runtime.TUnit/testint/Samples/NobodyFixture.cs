using _42.Testing.UI.Automation.Runtime.Users;

namespace _42.Testing.UI.Automation.Runtime.TUnit.IntegrationTests.Samples;

// A set-up whose role no pool user has, so it never runs.
public sealed class NobodyFixture : SharedFixture
{
    public const string SharedKey = "nobody";

    protected override UserRequirement RequiredUser => UserRequirement.WithRole("Nobody");

    protected override Task SetUpAsync(TestScope scope, CancellationToken cancellationToken)
    {
        throw new InvalidOperationException("The set-up of a role no user has ran.");
    }
}

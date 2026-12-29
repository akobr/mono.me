using System.Text.Json;

namespace _42.Platform.UI.Admin.Automation.Support;

// The Access section's calls of the mock API: window.storytellerMock.addMachine, which adds a machine to the project of
// the routes as its Owner would (any scopes, any credential kind), e.g. one a Contributor may neither reset nor delete,
// window.storytellerMock.setExhibition, which sets the deployment's exhibition (the demo project that onboarding offers
// to join) or turns it off, and window.storytellerMock.setAgreements and forgetAgreements, which publish new versions
// of the agreements or empty the account's record of them (424-279). The page shows each after its next load
// (App.GotoAsync keeps the tab's data). window.storytellerMock.staleSignIn, which makes the sign-in of the tab stale
// (424-264), counts at once. The changes of another person of the project (RemoveOwnMembershipAsync, DeleteProjectAsync) are
// requests to the mock's API, which the page does not know of until it asks.
public sealed partial class MockApi
{
    // The access point of the project of the routes.
    private string ProjectPoint => $"v1/access/points/{routes.Organization}.{routes.Project}";

    // machine: a MachineAccess as the API stores it, serialized as JSON with its own property names (Id, ObjectId,
    // Scopes as enum names such as "ConfigurationTransfer", CredentialKind, FederationRules).
    public async Task AddMachineAsync(object machine)
    {
        ArgumentNullException.ThrowIfNull(machine);

        await WaitForMockAsync("!!window.storytellerMock", "window.storytellerMock");
        var argument = JsonSerializer.Serialize(new
        {
            projectKey = $"{routes.Organization}.{routes.Project}",
            machine,
        });
        await app.Page.EvaluateAsync(
            "argument => { const { projectKey, machine } = JSON.parse(argument); window.storytellerMock.addMachine(projectKey, machine); }",
            argument);
    }

    // exhibition: the organization and the project of the deployment's exhibition (the seed's is exhibition/exhibition),
    // or null for a deployment without one, whatever the routes. The onboarding wizard asks for the exhibition once per
    // page load, so load the wizard first (the mock has started once it shows its steps), then call this and open the
    // wizard again. In the new-user scenario the MockApi is one of the test's own App.
    public async Task SetExhibitionAsync((string Organization, string Project)? exhibition)
    {
        await WaitForMockAsync("!!window.storytellerMock", "window.storytellerMock");
        var argument = JsonSerializer.Serialize(exhibition is { } value ? new { value.Organization, value.Project } : null);
        await app.Page.EvaluateAsync(
            "argument => { window.storytellerMock.setExhibition(JSON.parse(argument)); }",
            argument);
    }

    // Publishes new versions of the agreements, with the same links (the seed's are 0.1 of both, which every seeded
    // account accepted). The app loads the agreements once per page load: open a page again, and the account is asked
    // ("Our agreements changed", AgreementsDialog).
    public async Task SetAgreementsAsync(string customerLicense, string dataProcessing)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(customerLicense);
        ArgumentException.ThrowIfNullOrWhiteSpace(dataProcessing);

        await WaitForMockAsync("!!window.storytellerMock", "window.storytellerMock");
        var argument = JsonSerializer.Serialize(new { customerLicense, dataProcessing });
        await app.Page.EvaluateAsync(
            "argument => { const { customerLicense, dataProcessing } = JSON.parse(argument); window.storytellerMock.setAgreements(customerLicense, dataProcessing); }",
            argument);
    }

    // Empties the account's record of the agreements, as of an account created before them or through an invitation:
    // the next page load asks it ("Accept the agreements", AgreementsDialog).
    public async Task ForgetAgreementsAsync()
    {
        await WaitForMockAsync("!!window.storytellerMock", "window.storytellerMock");
        await app.Page.EvaluateAsync("() => { window.storytellerMock.forgetAgreements(); }");
    }

    // Makes the sign-in of the tab older than the API's step-up window: the operations that need a recent one ask for it
    // first (StepUpDialog), until the sign-in again.
    public async Task MakeSignInStaleAsync()
    {
        await WaitForMockAsync("!!window.storytellerMock", "window.storytellerMock");
        await app.Page.EvaluateAsync("() => { window.storytellerMock.staleSignIn(); }");
    }

    // Takes the signed-in user out of the project of the routes, as if somebody else did while the page is open: another
    // member (otherAccountId) becomes an Owner first, because a project keeps its last Owner.
    public async Task RemoveOwnMembershipAsync(string otherAccountId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(otherAccountId);

        var account = await FetchAsync("GET", "v1/access/account");
        var ownId = account.Json()?["Id"]?.GetValue<string>()
            ?? throw new InvalidOperationException($"The mock API has no account of the signed-in user: {account.Status} {account.Body}");
        await SendAsync("PUT", $"{ProjectPoint}/members/{otherAccountId}", new { Role = "Owner" });
        await SendAsync("DELETE", $"{ProjectPoint}/members/{ownId}");
    }

    // Deletes the project of the routes, as if somebody else did while the page is open; it stays restorable.
    public async Task DeleteProjectAsync()
    {
        await SendAsync("DELETE", $"{ProjectPoint}?confirm={routes.Organization}.{routes.Project}");
    }

    // FetchAsync for a setup that must work: an answer that is not a success throws with its text.
    private async Task SendAsync(string method, string path, object? body = null)
    {
        var answer = await FetchAsync(method, path, body);
        if (!answer.IsSuccess)
        {
            throw new InvalidOperationException($"The mock API refused {method} {path}: {answer.Status} {answer.Body}");
        }
    }
}

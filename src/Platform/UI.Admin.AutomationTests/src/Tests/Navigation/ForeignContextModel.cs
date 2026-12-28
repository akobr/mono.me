namespace _42.Platform.UI.Admin.AutomationTests.Tests.Navigation;

// The model of NavigationRoutingTests.Routing_ForeignContext_ShowsNoAccess in NavigationRoutingTests.json: the organization,
// and the project of the target's organization, which the test opens and which do not exist.
public sealed record ForeignContextModel(string Organization, string Project);

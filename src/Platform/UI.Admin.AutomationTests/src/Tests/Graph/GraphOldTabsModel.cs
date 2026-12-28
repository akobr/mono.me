namespace _42.Platform.UI.Admin.AutomationTests.Tests.Graph;

// The model of GraphNodeDetailTests.GraphDetail_UnknownKeyAndOldTabs_ShowNotFoundAndRedirect in GraphNodeDetailTests.json:
// the key of a subject that never existed, and what the old tab links carry and their redirects keep: the list's filter
// (q), the version (v) and the version it is compared from (from).
public sealed record GraphOldTabsModel(string Missing, string Filter, int Version, int FromVersion);

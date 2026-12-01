namespace _42.Platform.Exhibition.Director.Catalog;

// A page of the admin UI that fits the scenario: a path below {adminUrl}/{organization}/{project}/{view}/.
public sealed record ScenarioAdminLink(string Label, string Path);

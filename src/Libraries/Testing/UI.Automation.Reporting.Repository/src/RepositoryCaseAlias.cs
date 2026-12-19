namespace _42.Testing.UI.Automation.Reporting.Repository;

// An id of the case in another system, from the links of its front matter: links: { testiny: 491 } is the alias 491 of
// the system testiny, as the file writes the system's name. A link of a test ([TestCase(491)]) resolves to the case by
// it, and reports and publications still name the case by its own id.
public sealed record RepositoryCaseAlias(string System, string Id);

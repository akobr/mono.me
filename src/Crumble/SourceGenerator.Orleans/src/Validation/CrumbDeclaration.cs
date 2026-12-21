using _42.Crumble.SourceGenerator.Model;

namespace _42.Crumble.SourceGenerator.Validation;

/// <summary>What the compiler knows about one method with the real [Crumb] attribute.</summary>
internal sealed record CrumbDeclaration(string Identity, bool IsGenerated, CrumbProblem NotDiscoveredProblem, EquatableArray<CrumbProblem> Problems);

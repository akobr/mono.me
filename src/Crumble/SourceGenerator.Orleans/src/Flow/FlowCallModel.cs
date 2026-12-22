using _42.Crumble.SourceGenerator.Validation;

namespace _42.Crumble.SourceGenerator.Flow;

/// <summary>A call of a crumb by a delegate: what replaces it, or why nothing can. Plain values, to be cached.</summary>
/// <param name="Form">The method that is called.</param>
/// <param name="Key">The key of the crumb.</param>
/// <param name="LocationVersion">The version of the compiler's format of <paramref name="LocationData"/>.</param>
/// <param name="LocationData">The place of the call, as the compiler writes it for interceptors.</param>
/// <param name="Problem">Why the call cannot be replaced, or <see langword="null"/>.</param>
internal sealed record FlowCallModel(FlowCallForm Form, string Key, int LocationVersion, string LocationData, CrumbProblem? Problem);

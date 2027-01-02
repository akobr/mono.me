using _42.Crumble.SourceGenerator.Emit;

namespace _42.Crumble.SourceGenerator.Model;

internal sealed record CrumbClassModel(
    string Namespace,
    EquatableArray<NamespaceScopeModel> Scopes,
    string Name,
    EquatableArray<CrumbModel> Crumbs)
{
    public string FullName => string.IsNullOrEmpty(Namespace) ? Name : $"{Namespace}.{Name}";

    public string GlobalPrefix => string.IsNullOrEmpty(Namespace) ? "global::" : $"global::{GeneratedCode.Namespace(Namespace)}.";
}

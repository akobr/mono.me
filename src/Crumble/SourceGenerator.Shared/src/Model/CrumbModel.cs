namespace _42.Crumble.SourceGenerator.Model;

/// <param name="Identity">What tells the crumb apart from all others, see <see cref="Discovery.CrumbSyntaxReader.CreateIdentity"/>.</param>
/// <param name="GeneratedName">The class and the method, and a hash for overloads: the base of the names of the types that run the crumb.</param>
internal sealed record CrumbModel(
    string Identity,
    string Method,
    string GeneratedName,
    string Key,
    string? InputType,
    bool IsInputString,
    string? OutputType,
    bool IsAsync,
    bool IsSingleAndSynchronized,
    EquatableArray<CrumbEventModel> Events);

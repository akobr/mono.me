namespace _42.Crumble.SourceGenerator.Model;

internal sealed record CrumbModel(
    string Identity,
    string Method,
    string GrainName,
    string Key,
    string? InputType,
    string? OutputType,
    bool IsAsync,
    bool IsSingleAndSynchronized,
    EquatableArray<CrumbActionModel> Actions)
{
    public string GrainInterfaceName => $"I{GrainName}Grain";

    public string GrainClassName => $"{GrainName}Grain";

    public bool IsInputString => InputType is "string" or "String" or "System.String" or "global::System.String";
}

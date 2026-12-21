namespace _42.Crumble.SourceGenerator.Model;

internal sealed record CrumbModel(
    string Identity,
    string Method,
    string GrainName,
    string Key,
    string? InputType,
    bool IsInputString,
    string? OutputType,
    bool IsAsync,
    bool IsSingleAndSynchronized,
    EquatableArray<CrumbActionModel> Actions)
{
    public string GrainInterfaceName => $"I{GrainName}Grain";

    public string GrainClassName => $"{GrainName}Grain";
}

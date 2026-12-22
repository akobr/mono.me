using _42.Crumble.SourceGenerator.Emit;

namespace _42.Crumble.SourceGenerator.Flow;

/// <summary>
/// One of the methods that call a crumb by a delegate. The extension method and the interceptors that replace its calls
/// are both written from here, because the compiler requires the same signature.
/// </summary>
internal sealed record FlowCallForm(string Method, bool HasInput, bool HasOutput)
{
    public const string InputTypeParameter = "TInput";
    public const string OutputTypeParameter = "TOutput";
    public const string CrumbParameter = "crumb";
    public const string ExecuteMethod = "ExecuteCrumbAsync";
    public const string StartMethod = "StartCrumbAsync";

    public static IReadOnlyList<FlowCallForm> All { get; } =
    [
        new(ExecuteMethod, HasInput: false, HasOutput: false),
        new(ExecuteMethod, HasInput: true, HasOutput: false),
        new(ExecuteMethod, HasInput: false, HasOutput: true),
        new(ExecuteMethod, HasInput: true, HasOutput: true),
        new(StartMethod, HasInput: false, HasOutput: false),
        new(StartMethod, HasInput: true, HasOutput: false),
    ];

    private string TypeParameters => (HasInput, HasOutput) switch
    {
        (true, true) => $"<{InputTypeParameter}, {OutputTypeParameter}>",
        (true, false) => $"<{InputTypeParameter}>",
        (false, true) => $"<{OutputTypeParameter}>",
        _ => string.Empty,
    };

    private string Result => this switch
    {
        { Method: StartMethod } => $"{GeneratedCode.Task}<string>",
        { HasOutput: true } => $"{GeneratedCode.Task}<{OutputTypeParameter}>",
        _ => GeneratedCode.Task,
    };

    /// <summary>The extension method under the name <paramref name="name"/>.</summary>
    public string Signature(string name)
    {
        var input = HasInput ? $", {InputTypeParameter} input" : string.Empty;
        return $"public static {Result} {name}{TypeParameters}(this global::_42.Crumble.IFlowClient flow, global::System.Delegate {CrumbParameter}{input})";
    }

    /// <summary>The same call by the key of the crumb.</summary>
    public string CallByKey(string key)
    {
        return $"flow.{Method}{TypeParameters}({GeneratedCode.Literal(key)}{(HasInput ? ", input" : string.Empty)})";
    }
}

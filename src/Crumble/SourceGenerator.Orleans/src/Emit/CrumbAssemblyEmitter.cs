using System.Collections.Immutable;
using System.Text;
using _42.Crumble.SourceGenerator.Model;

namespace _42.Crumble.SourceGenerator.Emit;

/// <summary>
/// Writes what exists once per assembly. These files use no type as written by the user except in the registration
/// of triggers, which go through the fully qualified executors, so they do not depend on the using directives of a file.
/// </summary>
internal static class CrumbAssemblyEmitter
{
    // The members of an executor are the crumbs of the user, which can have any name. C# reserves names with two
    // consecutive underscores for generated code, so only these cannot be the name of a crumb.
    public const string GrainFactoryField = "__grainFactory";
    public const string ContextProviderField = "__contextProvider";

    public static IEnumerable<(string HintName, string Source)> Emit(ImmutableArray<CrumbFileModel> files)
    {
        if (files.IsDefaultOrEmpty)
        {
            yield break;
        }

        // the order of the additional files is not guaranteed, the output must not depend on it
        var classes = files
            .OrderBy(static file => file.HintName, StringComparer.Ordinal)
            .SelectMany(static file => file.Classes)
            .ToArray();

        var entryNamespace = FindEntryNamespace(classes.Select(static @class => @class.Namespace));
        var suffix = $"{MurmurHash3.Hash32(Encoding.UTF8.GetBytes(entryNamespace)):x8}";

        yield return ("CrumbExecutors.g.cs", EmitExecutorParts(classes));
        yield return ("GrainKeys.g.cs", EmitKeys(classes));
        yield return ("CrumbToGrainRegistrations.g.cs", EmitGrainRegistrations(classes, entryNamespace, suffix));
        yield return ("ActionRegistrations.g.cs", EmitActionRegistrations(classes, entryNamespace, suffix));
        yield return ("ExecutorTypeRegistrations.g.cs", EmitExecutorRegistrations(classes, entryNamespace, suffix));
        yield return ("CrumblesEntryPoint.g.cs", EmitEntryPoint(entryNamespace, suffix));
    }

    /// <summary>
    /// The namespace of <c>AddCrumbs()</c>: the longest one common to all crumbs, or the first one when they share none.
    /// </summary>
    private static string FindEntryNamespace(IEnumerable<string> namespaces)
    {
        var sorted = namespaces.Distinct(StringComparer.Ordinal).OrderBy(static @namespace => @namespace, StringComparer.Ordinal).ToArray();
        var common = sorted[0].Split('.');

        foreach (var @namespace in sorted.Skip(1))
        {
            var parts = @namespace.Split('.');
            var length = 0;

            while (length < common.Length && length < parts.Length && common[length] == parts[length])
            {
                length++;
            }

            common = common.Take(length).ToArray();
        }

        return common.Length > 0 ? string.Join(".", common) : sorted[0];
    }

    private static string EmitExecutorParts(IReadOnlyCollection<CrumbClassModel> classes)
    {
        var source = new StringBuilder();
        source.AppendLine(GeneratedCode.Header);

        foreach (var group in classes.GroupBy(static @class => (@class.Namespace, @class.Name)))
        {
            WriteOpenNamespace(source, group.Key.Namespace);
            source.AppendLine(GeneratedCode.Attribute);
            source.AppendLine($"public partial interface I{group.Key.Name}Executor");
            source.AppendLine("{");
            source.AppendLine("    // no member");
            source.AppendLine("}");
            source.AppendLine();
            source.AppendLine(GeneratedCode.Attribute);
            source.AppendLine($"public partial class {group.Key.Name}Executor");
            source.AppendLine("{");
            source.AppendLine($"    private readonly global::Orleans.IGrainFactory {GrainFactoryField};");
            source.AppendLine($"    private readonly global::_42.Crumble.ICrumbExecutionContextProvider? {ContextProviderField};");
            source.AppendLine();
            source.AppendLine($"    public {group.Key.Name}Executor(");
            source.AppendLine("        global::Orleans.IGrainFactory grainFactory,");
            source.AppendLine("        global::_42.Crumble.ICrumbExecutionContextProvider? contextProvider)");
            source.AppendLine("    {");
            source.AppendLine($"        {GrainFactoryField} = grainFactory;");
            source.AppendLine($"        {ContextProviderField} = contextProvider;");
            source.AppendLine("    }");
            source.AppendLine("}");
            WriteCloseNamespace(source, group.Key.Namespace);
        }

        return source.ToString();
    }

    private static string EmitKeys(IReadOnlyCollection<CrumbClassModel> classes)
    {
        var source = new StringBuilder();
        source.AppendLine(GeneratedCode.Header);

        foreach (var @namespace in classes.GroupBy(static @class => @class.Namespace))
        {
            WriteOpenNamespace(source, @namespace.Key);
            source.AppendLine(GeneratedCode.Attribute);
            source.AppendLine("public static class CrumbKeys");
            source.AppendLine("{");

            foreach (var group in @namespace.GroupBy(static @class => @class.Name))
            {
                source.AppendLine($"    public static class {GeneratedCode.Identifier(group.Key)}");
                source.AppendLine("    {");
                var names = new HashSet<string>(StringComparer.Ordinal);

                foreach (var crumb in group.SelectMany(static @class => @class.Crumbs))
                {
                    var name = names.Add(crumb.Method)
                        ? GeneratedCode.Identifier(crumb.Method)
                        : $"{crumb.Method}_{MurmurHash3.Hash32(Encoding.UTF8.GetBytes(crumb.Key)):x8}";

                    source.AppendLine($"        public const string {name} = {GeneratedCode.Literal(crumb.Key)};");
                }

                source.AppendLine("    }");
                source.AppendLine();
            }

            source.AppendLine("}");
            WriteCloseNamespace(source, @namespace.Key);
        }

        return source.ToString();
    }

    private static string EmitGrainRegistrations(IEnumerable<CrumbClassModel> classes, string @namespace, string suffix)
    {
        var body = new StringBuilder();

        foreach (var @class in classes)
        {
            foreach (var crumb in @class.Crumbs)
            {
                body.AppendLine($"        @this.RegisterCrumb({GeneratedCode.Literal(crumb.Key)}, typeof({@class.GlobalPrefix}{crumb.GrainInterfaceName}));");
            }
        }

        return WrapInExtensionClass(
            @namespace,
            $"CrumbToGrainRegisterExtensions_{suffix}",
            "public static global::_42.Crumble.ICrumbToGrainRegister RegisterCrumbs(this global::_42.Crumble.ICrumbToGrainRegister @this)",
            body.ToString());
    }

    private static string EmitActionRegistrations(IEnumerable<CrumbClassModel> classes, string @namespace, string suffix)
    {
        var body = new StringBuilder();

        foreach (var @class in classes)
        {
            foreach (var crumb in @class.Crumbs)
            {
                foreach (var action in crumb.Actions)
                {
                    WriteAction(body, @class, crumb, action);
                }
            }
        }

        return WrapInExtensionClass(
            @namespace,
            $"ActionRegistryExtensions_{suffix}",
            "public static global::_42.Crumble.IActionRegister RegisterActions(this global::_42.Crumble.IActionRegister @this)",
            body.ToString());
    }

    private static void WriteAction(StringBuilder body, CrumbClassModel @class, CrumbModel crumb, CrumbActionModel action)
    {
        if (crumb.InputType is null)
        {
            // a trigger always passes its input, CRUMB0006 reports a crumb that takes none
            return;
        }

        string actionType;
        string inputType;
        string initializer;

        // a trigger only starts its crumb and does not wait for it, a call through the executor would
        var service = "global::_42.Crumble.IFlowClient";
        var call = $"StartCrumbAsync({GeneratedCode.Literal(crumb.Key)}, input)";

        switch (action.Type)
        {
            case CrumbActionType.Time:
                actionType = "global::_42.Crumble.TimeActionAttribute";
                inputType = "global::System.DateTime";
                initializer = $"new {actionType}({GeneratedCode.Literal(action.Cron!)}) {{ TimeZone = {GeneratedCode.LiteralOrNull(action.TimeZone)} }}";
                break;

            case CrumbActionType.Message:
                actionType = "global::_42.Crumble.MessageActionAttribute";
                inputType = "global::_42.Crumble.MessageModel";
                initializer = $"new {actionType}() {{ QueueKey = {GeneratedCode.LiteralOrNull(action.ContextKey)} }}";

                // a message is deleted only after its crumb has succeeded
                service = $"{@class.GlobalPrefix}I{@class.Name}Executor";
                call = $"{GeneratedCode.Identifier(crumb.Method)}({(crumb.IsInputString ? "input.MessageText" : "input")})";
                break;

            case CrumbActionType.Volume:
                actionType = "global::_42.Crumble.VolumeActionAttribute";
                inputType = "string";
                initializer = $"new {actionType}() {{ VolumeKey = {GeneratedCode.LiteralOrNull(action.ContextKey)}, PathFilter = {GeneratedCode.LiteralOrNull(action.Filter)} }}";
                break;

            default:
                return;
        }

        body.AppendLine($"        @this.RegisterAction(new global::_42.Crumble.ActionModel<{actionType}, {inputType}>()");
        body.AppendLine("        {");
        body.AppendLine($"            Action = {initializer},");
        body.AppendLine($"            CrumbKey = {GeneratedCode.Literal(crumb.Key)},");

        if (crumb.IsSingleAndSynchronized)
        {
            body.AppendLine("            IsSingleAndSynchronized = true,");
        }

        body.AppendLine("            Executor = (services, input) =>");
        body.AppendLine("            {");
        body.AppendLine($"                var service = global::Microsoft.Extensions.DependencyInjection.ServiceProviderServiceExtensions.GetRequiredService<{service}>(services);");
        body.AppendLine($"                return service.{call};");
        body.AppendLine("            },");
        body.AppendLine("        });");
    }

    private static string EmitExecutorRegistrations(IEnumerable<CrumbClassModel> classes, string @namespace, string suffix)
    {
        var body = new StringBuilder();

        foreach (var @class in classes.GroupBy(static @class => @class.FullName).Select(static group => group.First()))
        {
            body.AppendLine($"        global::Microsoft.Extensions.DependencyInjection.ServiceCollectionServiceExtensions.AddTransient<{@class.GlobalPrefix}I{@class.Name}Executor, {@class.GlobalPrefix}{@class.Name}Executor>(@this);");
        }

        return WrapInExtensionClass(
            @namespace,
            $"ExecutorsTypeRegistryExtensions_{suffix}",
            "public static global::Microsoft.Extensions.DependencyInjection.IServiceCollection RegisterExecutors(this global::Microsoft.Extensions.DependencyInjection.IServiceCollection @this)",
            body.ToString());
    }

    private static string EmitEntryPoint(string @namespace, string suffix)
    {
        var body = new StringBuilder();
        body.AppendLine("        @this.RegisterExecutors();");
        body.AppendLine("        global::Microsoft.Extensions.DependencyInjection.OptionsServiceCollectionExtensions.Configure<global::_42.Crumble.CrumbToGrainRegistryOptions>(@this, config => config.RegisterCrumbs());");
        body.AppendLine("        global::Microsoft.Extensions.DependencyInjection.OptionsServiceCollectionExtensions.Configure<global::_42.Crumble.ActionRegistryOptions>(@this, config => config.RegisterActions());");

        return WrapInExtensionClass(
            @namespace,
            $"CrumblesEntryPoint_{suffix}",
            "public static global::Microsoft.Extensions.DependencyInjection.IServiceCollection AddCrumbs(this global::Microsoft.Extensions.DependencyInjection.IServiceCollection @this)",
            body.ToString());
    }

    private static string WrapInExtensionClass(string @namespace, string className, string signature, string body)
    {
        var source = new StringBuilder();
        source.AppendLine(GeneratedCode.Header);
        WriteOpenNamespace(source, @namespace);
        source.AppendLine(GeneratedCode.Attribute);
        source.AppendLine($"public static class {className}");
        source.AppendLine("{");
        source.AppendLine($"    {signature}");
        source.AppendLine("    {");
        source.Append(body);
        source.AppendLine("        return @this;");
        source.AppendLine("    }");
        source.AppendLine("}");
        WriteCloseNamespace(source, @namespace);
        return source.ToString();
    }

    private static void WriteOpenNamespace(StringBuilder source, string @namespace)
    {
        if (@namespace.Length > 0)
        {
            source.AppendLine($"namespace {GeneratedCode.Namespace(@namespace)}");
            source.AppendLine("{");
        }
    }

    private static void WriteCloseNamespace(StringBuilder source, string @namespace)
    {
        if (@namespace.Length > 0)
        {
            source.AppendLine("}");
        }

        source.AppendLine();
    }
}

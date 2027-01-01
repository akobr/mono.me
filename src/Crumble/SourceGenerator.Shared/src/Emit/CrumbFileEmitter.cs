using System.Text;
using _42.Crumble.SourceGenerator.Model;

namespace _42.Crumble.SourceGenerator.Emit;

/// <summary>
/// Writes what runs the crumbs of one source file, and the members of their executors. The file gets the using directives of its source, and
/// so nothing else is imported: everything that is not a type written by the user is fully qualified.
/// </summary>
internal static class CrumbFileEmitter
{
    public static string Emit(CrumbFileModel file, CrumbHost host)
    {
        var source = new StringBuilder();
        source.AppendLine(GeneratedCode.Header);

        if (file.Usings.Length > 0)
        {
            source.AppendLine(file.Usings);
            source.AppendLine();
        }

        foreach (var @class in file.Classes)
        {
            foreach (var scope in @class.Scopes)
            {
                source.AppendLine($"namespace {GeneratedCode.Namespace(scope.Name)}");
                source.AppendLine("{");

                if (scope.Usings.Length > 0)
                {
                    source.AppendLine(scope.Usings);
                    source.AppendLine();
                }
            }

            WriteExecutor(source, @class, host);

            foreach (var crumb in @class.Crumbs)
            {
                host.WriteCrumb(source, @class, crumb);
            }

            foreach (var _ in @class.Scopes)
            {
                source.AppendLine("}");
            }
        }

        return source.ToString();
    }

    private static void WriteExecutor(StringBuilder source, CrumbClassModel @class, CrumbHost host)
    {
        // the attribute cannot repeat on the parts of a type, so it is on the part in CrumbAssemblyEmitter
        source.AppendLine($"public partial interface I{@class.Name}Executor");
        source.AppendLine("{");

        foreach (var crumb in @class.Crumbs)
        {
            source.AppendLine($"    {Signature(crumb)};");
        }

        source.AppendLine("}");
        source.AppendLine();
        source.AppendLine($"public partial class {@class.Name}Executor : I{@class.Name}Executor");
        source.AppendLine("{");

        foreach (var crumb in @class.Crumbs)
        {
            source.AppendLine($"    public {Signature(crumb)}");
            source.AppendLine("    {");
            host.WriteExecutorMethod(source, crumb);
            source.AppendLine("    }");
            source.AppendLine();
        }

        source.AppendLine("}");
        source.AppendLine();
    }

    private static string Signature(CrumbModel crumb)
    {
        return $"{GeneratedCode.ResultType(crumb)} {GeneratedCode.Identifier(crumb.Method)}({GeneratedCode.Parameter(crumb)})";
    }
}

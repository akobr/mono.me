using System.Text;

namespace _42.Crumble.SourceGenerator.Discovery;

/// <summary>
/// The default key of a crumb. It must stay the same as <c>MethodInfoExtensions.GetCrumbKey</c> in Runtime.Core,
/// so it uses only what both syntax and reflection see in the same form: no type names of parameters.
/// </summary>
internal static class CrumbKeyCalculator
{
    public static string Calculate(string typeFullName, string typeName, string method, int genericArity, int parameterCount)
    {
        var identity = $"{typeFullName}.{method}~{genericArity}/{parameterCount}";
        var hash = MurmurHash3.Hash32(Encoding.UTF8.GetBytes(identity));
        return $"{typeName}.{method}.{hash:x8}";
    }
}

using System.Reflection;
using System.Text;

namespace _42.Crumble;

public static class MethodInfoExtensions
{
    public static string GetCrumbKey(this MethodInfo @this)
    {
        ArgumentNullException.ThrowIfNull(@this);

        if (@this is { DeclaringType: null })
        {
            throw new ArgumentException(
                "The delegate must be a valid method which represent a crumb, has [Crumb] attribute.",
                nameof(@this));
        }

        var crumbAttribute = @this.GetCustomAttribute<CrumbAttribute>();

        if (crumbAttribute is null)
        {
            throw new ArgumentException(
                "The delegate must be a valid method which represent a crumb, has [Crumb] attribute.",
                nameof(@this));
        }

        var crumbKey = !string.IsNullOrWhiteSpace(crumbAttribute.Key)
            ? crumbAttribute.Key
            : CalculateCrumbKey(@this);

        return crumbKey;
    }

    // Must stay the same as CrumbKeyCalculator in the source generator, which sees the method only as syntax:
    // no type names of parameters, which the two would write differently.
    private static string CalculateCrumbKey(MethodInfo method)
    {
        var type = method.DeclaringType!;
        var genericArity = method.IsGenericMethod ? method.GetGenericArguments().Length : 0;
        var identity = $"{type.FullName}.{method.Name}~{genericArity}/{method.GetParameters().Length}";
        var hash = MurmurHash3.Hash32(Encoding.UTF8.GetBytes(identity));
        return $"{type.Name}.{method.Name}.{hash:x8}";
    }
}

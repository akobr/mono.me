using System.Reflection;
using System.Text.Json.Serialization.Metadata;

namespace _42.Crumble;

/// <summary>
/// JSON has only the items of a collection. This refuses one that is more than that: a class with members of its own, and one
/// that compares its items in another way, such as a dictionary without upper and lower case.
/// </summary>
internal static class CollectionCheck
{
    private const BindingFlags OwnMembers = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly;

    /// <summary>A modifier for the resolver of the types.</summary>
    public static void Add(JsonTypeInfo declared)
    {
        if (declared.Kind is not (JsonTypeInfoKind.Enumerable or JsonTypeInfoKind.Dictionary))
        {
            return;
        }

        var onSerializing = declared.OnSerializing;
        declared.OnSerializing = value =>
        {
            RefuseOwnMembers(value.GetType());
            RefuseOtherComparer(value);
            onSerializing?.Invoke(value);
        };
    }

    private static void RefuseOwnMembers(Type type)
    {
        var hasMembers = false;
        var current = type;

        while (current is not null && current.Namespace?.Split('.')[0] != "System")
        {
            hasMembers |= current.GetFields(OwnMembers).Length > 0;
            current = current.BaseType;
        }

        if (hasMembers && current is not null && current != typeof(object))
        {
            throw new NotSupportedException($"{type} is a collection with members of its own, and its JSON would have only the items.");
        }
    }

    private static void RefuseOtherComparer(object value)
    {
        // an immutable collection calls it KeyComparer
        var property = value.GetType().GetProperty("Comparer") ?? value.GetType().GetProperty("KeyComparer");

        if (property?.GetValue(value) is not { } comparer || property.PropertyType is not { IsGenericType: true } declared)
        {
            return;
        }

        var isSorted = declared.GetGenericTypeDefinition() == typeof(IComparer<>);
        var standard = (isSorted ? typeof(Comparer<>) : typeof(EqualityComparer<>))
            .MakeGenericType(declared.GenericTypeArguments)
            .GetProperty(nameof(Comparer<>.Default))!
            .GetValue(null);

        if (!comparer.Equals(standard) && (isSorted || !comparer.Equals(StringComparer.Ordinal)))
        {
            throw new NotSupportedException($"A {value.GetType()} compares by {comparer.GetType()}, and its JSON would not say so.");
        }
    }
}

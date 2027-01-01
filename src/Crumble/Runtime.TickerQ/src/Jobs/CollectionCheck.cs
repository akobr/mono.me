using System.Collections;
using System.Collections.Immutable;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text.Json.Serialization.Metadata;

namespace _42.Crumble;

/// <summary>
/// JSON has only the items of a collection. This refuses one that is more than that: a class with members of its own, one that
/// compares its items in another way, such as a dictionary without upper and lower case, and one that an interface hides, when
/// JSON creates another kind of collection for the interface.
/// </summary>
internal static class CollectionCheck
{
    private const BindingFlags OwnMembers = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly;

    /// <summary>What a collection says about itself. The comparer has a check of its own.</summary>
    private static readonly HashSet<string> NoData =
    [
        nameof(IDictionary.Count),
        nameof(IDictionary.IsReadOnly),
        nameof(IDictionary.IsFixedSize),
        nameof(IDictionary.IsSynchronized),
        nameof(IDictionary.SyncRoot),
        nameof(IDictionary.Keys),
        nameof(IDictionary.Values),
        nameof(Dictionary<,>.Comparer),
        nameof(ImmutableDictionary<,>.KeyComparer),
    ];

    /// <summary>The interfaces that take more items, and for which JSON creates a collection that does not sort them.</summary>
    private static readonly Type[] SortedByNobody = [typeof(ISet<>), typeof(IDictionary<,>), typeof(IImmutableSet<>), typeof(IImmutableDictionary<,>)];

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
            RefuseSetAsCollection(value, declared.Type);
            RefuseOtherComparer(value, declared.Type);
            RefuseKeysWithoutType(value, declared);
            onSerializing?.Invoke(value);
        };
    }

    private static void RefuseOwnMembers(Type type)
    {
        if (type.IsDefined(typeof(CompilerGeneratedAttribute), inherit: false))
        {
            return; // a method with yield return or a collection expression, whose members only make the items
        }

        var members = new List<MemberInfo>();
        var current = type;

        while (current is not null && current.Namespace?.Split('.')[0] != "System")
        {
            members.AddRange(current.GetMembers(OwnMembers));
            current = current.BaseType;
        }

        // One that implements the interface itself has to keep its items somewhere. A public member is more than that, and a
        // second one with an [Id] can be: nobody sees whether it has only the items too.
        var hasMore = current == typeof(object)
            ? members.Any(IsPublicValue) || members.Count(CarriedMembers.HasId) > 1
            : members.Any(static member => member is FieldInfo);

        if (hasMore)
        {
            throw new NotSupportedException($"{type} is a collection with members of its own, and its JSON would have only the items.");
        }
    }

    private static bool IsPublicValue(MemberInfo member) => member switch
    {
        FieldInfo field => field.IsPublic,
        PropertyInfo { GetMethod.IsPublic: true } property => !NoData.Contains(property.Name)
            && property.GetIndexParameters().Length == 0
            && (HasFieldOfItsOwn(property) || (property.SetMethod is { IsPublic: true } && property.Name != nameof(List<>.Capacity))),
        _ => false,
    };

    /// <summary>Whether it is a property like <c>Name { get; }</c>, and not one that can have its value from the items.</summary>
    private static bool HasFieldOfItsOwn(PropertyInfo property)
    {
        return property.DeclaringType!.GetField($"<{property.Name}>k__BackingField", OwnMembers) is not null;
    }

    private static void RefuseSetAsCollection(object value, Type declared)
    {
        if (IsGeneric(declared, typeof(ICollection<>)) && typeof(ISet<>).MakeGenericType(declared.GenericTypeArguments).IsInstanceOfType(value))
        {
            throw new NotSupportedException($"A {value.GetType()} that is declared as {declared} would arrive as a list, which takes an item twice. Declare it as a set.");
        }
    }

    /// <summary>A dictionary that declares no type for its keys gets them as texts.</summary>
    private static void RefuseKeysWithoutType(object value, JsonTypeInfo declared)
    {
        if (declared.KeyType == typeof(string)
            && value is IDictionary items
            && items.Keys.Cast<object>().FirstOrDefault(static key => key is not string) is { } other)
        {
            throw new NotSupportedException($"A key of a {value.GetType()} is a {other.GetType()} and would arrive as a text. Declare a dictionary with the type of its keys.");
        }
    }

    private static void RefuseOtherComparer(object value, Type type)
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

        if (isSorted && (type == typeof(IDictionary) || SortedByNobody.Any(definition => IsGeneric(type, definition))))
        {
            throw new NotSupportedException($"A {value.GetType()} that is declared as {type} would arrive as a collection that does not sort its items. Declare it as what it is.");
        }
    }

    private static bool IsGeneric(Type type, Type definition) => type.IsGenericType && type.GetGenericTypeDefinition() == definition;
}

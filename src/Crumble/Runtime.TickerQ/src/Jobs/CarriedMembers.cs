using System.Reflection;
using System.Text.Json.Serialization.Metadata;

namespace _42.Crumble;

/// <summary>
/// Makes JSON carry the members of an object that it cannot set, and the ones that Orleans carries although JSON leaves them
/// out: each one with <c>[Id]</c>, also when it is not public or has <c>[JsonIgnore]</c>. So none of the members that Orleans
/// carries is lost. JSON has to be able to create the object, though, for which Orleans needs no constructor.
/// </summary>
internal static class CarriedMembers
{
    private const BindingFlags OwnMembers = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly;

    /// <summary>Whether Orleans carries a member. By the name of the attribute, because this host does not reference Orleans.</summary>
    public static bool HasId(MemberInfo member)
    {
        return member.CustomAttributes.Any(static attribute => attribute.AttributeType.FullName == "Orleans.IdAttribute");
    }

    /// <summary>A modifier for the resolver of the types.</summary>
    public static void Carry(JsonTypeInfo declared)
    {
        if (declared.Kind != JsonTypeInfoKind.Object)
        {
            return;
        }

        foreach (var member in FindMembersWithId(declared.Type))
        {
            CarryLeftOut(declared, member);
        }

        foreach (var property in declared.Properties)
        {
            // one without a getter has [JsonIgnore]
            if (property is { Get: not null, Set: null, AssociatedParameter: null, AttributeProvider: MemberInfo member })
            {
                property.Set = GetWriter(member);
            }
        }
    }

    private static void CarryLeftOut(JsonTypeInfo declared, MemberInfo member)
    {
        var property = declared.Properties.FirstOrDefault(property => property.AttributeProvider is MemberInfo known && IsSame(known, member));

        if (property is null)
        {
            property = declared.CreateJsonPropertyInfo(GetValueType(member), $"{member.DeclaringType!.Name}.{member.Name}");
            property.AttributeProvider = member;
            declared.Properties.Add(property);
        }

        property.Get ??= GetReader(member);
        property.ShouldSerialize = null;
    }

    private static IEnumerable<MemberInfo> FindMembersWithId(Type type)
    {
        for (var current = type; current is not null && current != typeof(object); current = current.BaseType)
        {
            foreach (var member in current.GetMembers(OwnMembers))
            {
                if (CanRead(member) && HasId(member))
                {
                    yield return member;
                }
            }
        }
    }

    private static bool IsSame(MemberInfo one, MemberInfo other) => one.Name == other.Name && one.DeclaringType == other.DeclaringType;

    private static bool CanRead(MemberInfo member) => member is FieldInfo || (member is PropertyInfo property && property.CanRead && property.GetIndexParameters().Length == 0);

    private static Type GetValueType(MemberInfo member) => member is FieldInfo field ? field.FieldType : ((PropertyInfo)member).PropertyType;

    private static Func<object, object?> GetReader(MemberInfo member) => member is FieldInfo field ? field.GetValue : ((PropertyInfo)member).GetValue;

    /// <summary>Gives <see langword="null"/> for a member that is calculated: the copy calculates it again.</summary>
    private static Action<object, object?>? GetWriter(MemberInfo member)
    {
        if (member is FieldInfo field)
        {
            return field.SetValue;
        }

        var property = (PropertyInfo)member;

        // the setter of a property that a base class declares as private is only on that class
        var declared = property.DeclaringType!.GetProperty(property.Name, OwnMembers, null, property.PropertyType, [], null) ?? property;

        return declared.CanWrite
            ? declared.SetValue
            : declared.DeclaringType!.GetField($"<{property.Name}>k__BackingField", OwnMembers) is { } backing ? backing.SetValue : null;
    }
}

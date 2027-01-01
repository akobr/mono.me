// the attribute of Orleans, which the runtime knows by its name only
namespace Orleans;

[AttributeUsage(AttributeTargets.Field | AttributeTargets.Property)]
internal sealed class IdAttribute(uint id) : Attribute
{
    public uint Id => id;
}

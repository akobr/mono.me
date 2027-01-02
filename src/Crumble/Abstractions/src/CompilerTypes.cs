// What the compiler needs for init setters and required members. The framework has it since .NET 5 and .NET 7.
#if NET
using System.Runtime.CompilerServices;

// A library built against the netstandard2.0 version of this assembly finds the type of each init setter here. In an
// application on .NET the setters are those of this version, whose type is the one of the framework. Without the forward
// the library fails there with a MissingMethodException.
[assembly: TypeForwardedTo(typeof(IsExternalInit))]
#else
#pragma warning disable SA1402, SA1403, SA1649 // one file for what belongs together and is not ours to design

namespace System.Runtime.CompilerServices
{
    internal static class IsExternalInit;

    [AttributeUsage(AttributeTargets.Class | AttributeTargets.Struct | AttributeTargets.Field | AttributeTargets.Property, Inherited = false)]
    internal sealed class RequiredMemberAttribute : Attribute;

    [AttributeUsage(AttributeTargets.All, AllowMultiple = true, Inherited = false)]
    internal sealed class CompilerFeatureRequiredAttribute(string featureName) : Attribute
    {
        public string FeatureName { get; } = featureName;
    }
}

namespace System.Diagnostics.CodeAnalysis
{
    /// <summary>The compiler puts it on the copy constructor of a record with required members.</summary>
    [AttributeUsage(AttributeTargets.Constructor, Inherited = false)]
    internal sealed class SetsRequiredMembersAttribute : Attribute;
}
#endif

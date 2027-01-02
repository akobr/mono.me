// The generator targets netstandard2.0, which does not have the types the compiler needs for records.
#pragma warning disable SA1403 // the polyfill must live in the namespace the compiler looks for
namespace System.Runtime.CompilerServices
{
    internal static class IsExternalInit
    {
        // no member
    }
}

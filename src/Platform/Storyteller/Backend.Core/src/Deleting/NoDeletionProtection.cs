using System.Diagnostics.CodeAnalysis;

namespace _42.Platform.Storyteller.Deleting;

// The default: the deployment protects nothing.
public sealed class NoDeletionProtection : IDeletionProtection
{
    public static NoDeletionProtection Instance { get; } = new();

    public bool IsProtected(string accessPointKey, [NotNullWhen(true)] out string? reason)
    {
        reason = null;
        return false;
    }
}

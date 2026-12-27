namespace _42.Platform.Storyteller;

// What an organization is for (AccessPoint.Type). Stored, so the values never change. Strings, not an enum, like the
// capacity of an account: an older API still reads the access point.
public static class OrganizationTypes
{
    // One person's own organization. An account has at most one, and its plans are the personal ones.
    public const string Personal = "Personal";

    // Everything else, and every organization created before the types: a stored access point without a type.
    public const string Commercial = "Commercial";
}

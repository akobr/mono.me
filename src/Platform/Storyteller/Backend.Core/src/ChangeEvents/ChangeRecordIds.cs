namespace _42.Platform.Storyteller.ChangeEvents;

// The ids of change records: chg.{guid}, a version 7 GUID in the N format, so the order of the ids is the order of their
// creation. No listing's id prefix ({view}.{typeCode}., {view}.cnf., kv., kvv.) matches a GUID after "chg.", also in a
// view named "chg", and a record has none of the properties the listings filter on.
public static class ChangeRecordIds
{
    public const string Prefix = "chg.";

    public static string New(DateTimeOffset time)
    {
        return $"{Prefix}{Guid.CreateVersion7(time):N}";
    }
}

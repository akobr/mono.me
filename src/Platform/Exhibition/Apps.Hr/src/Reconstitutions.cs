namespace _42.Platform.Exhibition.Apps.Hr;

// How an employee is put back together after an incident: the method of the tenant's list whose turn it is, and what
// ToonDayHR writes into the file about it.
internal static class Reconstitutions
{
    // The methods take turns by the count of the session's reconstitutions, so the same clicks give the same answers.
    // Null for a tenant whose configuration lists none.
    public static string? Pick(IReadOnlyList<string>? methods, int reconstitutionsBefore)
    {
        return methods is { Count: > 0 } ? methods[reconstitutionsBefore % methods.Count] : null;
    }

    // A fixed text per method that the schema of ToonDayHR allows. Another method is the tenant's own business.
    public static string Describe(string? method)
    {
        return method switch
        {
            "accordion-shake" => "Shaken back into shape. May play a faint tune when walking.",
            "inflate-with-bicycle-pump" => "Inflated back to regulation size. Please keep away from cacti.",
            "peel-off-the-pavement" => "Peeled off the pavement and popped back into three dimensions.",
            "reassemble-from-ashes" => "Swept up and reassembled. The eyebrows will follow.",
            null => "Dusted off and sent back to work. Nobody wrote down how.",
            _ => "Put back together by a method that the manual does not cover yet.",
        };
    }
}

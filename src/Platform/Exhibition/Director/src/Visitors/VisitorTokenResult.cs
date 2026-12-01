namespace _42.Platform.Exhibition.Director.Visitors;

// Subject is the user id of a valid token; Reason says in a word why a token was refused, for the log.
internal sealed record VisitorTokenResult(VisitorTokenStatus Status, string? Subject = null, string? Reason = null)
{
    public static VisitorTokenResult KeysUnavailable { get; } = new(VisitorTokenStatus.KeysUnavailable);

    public static VisitorTokenResult Valid(string subject)
    {
        return new VisitorTokenResult(VisitorTokenStatus.Valid, subject);
    }

    public static VisitorTokenResult Refused(string reason)
    {
        return new VisitorTokenResult(VisitorTokenStatus.Refused, Reason: reason);
    }
}

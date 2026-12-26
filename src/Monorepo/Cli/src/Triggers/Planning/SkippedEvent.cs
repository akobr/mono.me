namespace _42.Monorepo.Cli.Triggers.Planning;

/// <param name="Event">The name of the event.</param>
/// <param name="Item">The item that declares it.</param>
/// <param name="Reason">Why it does not run.</param>
/// <param name="IsAffected">Whether something the event covers is affected.</param>
public sealed record SkippedEvent(string Event, string Item, string Reason, bool IsAffected);
